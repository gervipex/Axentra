using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Axentra.Core;

public sealed record AvailableUpdate(Version Version, string DownloadUrl, string Sha256, long Bytes);

/// <summary>Busca y descarga versiones publicadas en GitHub. No envía datos del equipo.</summary>
public sealed class UpdateService(HttpClient http, string repository)
{
    private const string AssetName = "Axentra.exe";
    private const long MaxBytes = 500L * 1024 * 1024;

    internal sealed record Asset([property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("browser_download_url")] string? Url,
        [property: JsonPropertyName("digest")] string? Digest, [property: JsonPropertyName("size")] long Size);
    internal sealed record Release([property: JsonPropertyName("tag_name")] string? Tag,
        [property: JsonPropertyName("assets")] List<Asset>? Assets);

    public static UpdateService Create(string repository, Version current)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Axentra/{current.ToString(3)}");
        return new(http, repository);
    }

    /// <summary>Devuelve la versión nueva, o null si la actual es la última.</summary>
    public async Task<AvailableUpdate?> CheckAsync(Version current, CancellationToken token = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await http.GetAsync($"https://api.github.com/repos/{repository}/releases/latest", limit.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidOperationException("No hay ninguna versión publicada a la que se pueda acceder.");
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(limit.Token), current);
    }

    public AvailableUpdate? Parse(string json, Version current)
    {
        var release = Json.Read<Release>(json);
        if (!Version.TryParse(release?.Tag?.TrimStart('v'), out var version) || version.Build < 0 || version <= Normalize(current)) return null;
        var asset = release!.Assets?.FirstOrDefault(a => a.Name == AssetName);
        // Sin huella no hay forma de saber si la descarga ha llegado entera.
        if (asset is not { Url: { } url, Digest: { } digest } || !digest.StartsWith("sha256:") || asset.Size is <= 0 or > MaxBytes) return null;
        if (!url.StartsWith($"https://github.com/{repository}/releases/download/", StringComparison.OrdinalIgnoreCase)) return null;
        return new(version, url, digest["sha256:".Length..], asset.Size);
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public async Task DownloadAsync(AvailableUpdate update, string destination, IProgress<double>? progress = null, CancellationToken token = default)
    {
        try
        {
            using var response = await http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(token))
            await using (var file = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[128 * 1024];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, token)) > 0)
                {
                    total += read;
                    if (total > update.Bytes) throw new InvalidDataException("La descarga es más grande de lo esperado.");
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), token);
                    progress?.Report(100.0 * total / update.Bytes);
                }
            }
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("La descarga no ha llegado bien. Vuelve a intentarlo.");
        }
        catch
        {
            TryDelete(destination);
            throw;
        }
    }

    public static string NewFile(string exe) => exe + ".nueva";
    public static string OldFile(string exe) => exe + ".anterior";

    /// <summary>Pone la versión descargada en el sitio de la actual. Windows deja renombrar un programa abierto, pero no borrarlo.</summary>
    public static void Swap(string exe)
    {
        File.Move(exe, OldFile(exe), overwrite: true);
        try { File.Move(NewFile(exe), exe); }
        catch
        {
            File.Move(OldFile(exe), exe);
            throw;
        }
    }

    /// <summary>Abre el programa solo si es exactamente el publicado. Mientras se comprueba y se abre nadie lo puede cambiar: puede ir con permiso de administrador.</summary>
    public static bool StartVerified(string exe, string sha256, string arguments)
    {
        using var locked = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Convert.ToHexString(SHA256.HashData(locked)).Equals(sha256, StringComparison.OrdinalIgnoreCase)) return false;
        Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false })?.Dispose();
        return true;
    }

    /// <summary>Deshace <see cref="Swap"/> si la versión nueva no se puede abrir.</summary>
    public static void Undo(string exe) => File.Move(OldFile(exe), exe, overwrite: true);

    /// <summary>Borra la versión anterior; puede tardar un momento en cerrarse.</summary>
    public static async Task RemoveOldAsync(string exe)
    {
        for (var i = 0; i < 10 && File.Exists(OldFile(exe)) && !TryDelete(OldFile(exe)); i++) await Task.Delay(1000);
    }

    private static bool TryDelete(string file)
    {
        try { File.Delete(file); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
