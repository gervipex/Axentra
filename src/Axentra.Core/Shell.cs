using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Axentra.Core;

public sealed record CommandResult(int ExitCode, string Output, string Error);

public static class Shell
{
    // Las herramientas de consola de Windows escriben en la página de códigos OEM del sistema.
    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    static Shell() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static bool IsAdmin { get; } = CheckAdmin();

    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(nint token, int what, out int value, int size, out int needed);

    /// <summary>Es administrador porque se aceptó el aviso de Windows; false si en este PC no hay avisos.</summary>
    public static bool WasGranted
    {
        get
        {
            const int elevationType = 18, full = 2;
            using var identity = WindowsIdentity.GetCurrent();
            return GetTokenInformation(identity.Token, elevationType, out var value, 4, out _) && value == full;
        }
    }

    private static bool CheckAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Abre la carpeta del archivo y lo deja seleccionado.</summary>
    public static void ShowInExplorer(string file) =>
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{file}\"")?.Dispose();

    public static string System32(string file) => Path.Combine(Environment.SystemDirectory, file);

    public static async Task<CommandResult> RunAsync(string file, IEnumerable<string> arguments, Encoding? encoding = null,
        int timeoutSeconds = 120)
    {
        encoding ??= Encoding.GetEncoding((int)GetOEMCP());
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = encoding, StandardErrorEncoding = encoding,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"No se pudo abrir {file}.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return new(process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException("Windows ha tardado demasiado en responder.");
        }
    }

    public static Task<CommandResult> PowerShellAsync(string script, int timeoutSeconds = 120)
    {
        script = "$ProgressPreference='SilentlyContinue';$ErrorActionPreference='Stop';" +
                 "[Console]::OutputEncoding=New-Object System.Text.UTF8Encoding $false;" + script;
        return RunAsync(System32(@"WindowsPowerShell\v1.0\powershell.exe"),
            ["-NoProfile", "-NonInteractive", "-OutputFormat", "Text", "-EncodedCommand",
             Convert.ToBase64String(Encoding.Unicode.GetBytes(script))],
            Encoding.UTF8, timeoutSeconds);
    }

    /// <summary>Abre una consola visible con permisos de administrador para tareas largas de Windows.</summary>
    public static void OpenAdminConsole(string command) =>
        Process.Start(new ProcessStartInfo(System32("cmd.exe"), "/k " + command) { UseShellExecute = true, Verb = "runas" })?.Dispose();
}

public sealed record PowerPlan(Guid Id, string Name, bool Active);

public static partial class PowerPlans
{
    /// <summary>El plan normal de Windows, igual en todos los equipos.</summary>
    public static Guid Balanced { get; } = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    public static IReadOnlyList<PowerPlan> Parse(string output) =>
        PlanPattern().Matches(output)
            .Select(m => new PowerPlan(Guid.Parse(m.Groups[1].Value), m.Groups[2].Value.Trim(), m.Groups[3].Success)).ToList();

    public static async Task<IReadOnlyList<PowerPlan>> ListAsync() =>
        Parse((await Shell.RunAsync(Shell.System32("powercfg.exe"), ["/list"])).Output);

    public static async Task ActivateAsync(PowerPlan plan)
    {
        var result = await Shell.RunAsync(Shell.System32("powercfg.exe"), ["/setactive", plan.Id.ToString()]);
        if (result.ExitCode != 0) throw new InvalidOperationException("Windows no ha aceptado el cambio de plan de energía.");
    }

    [GeneratedRegex(@"([0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})\s+\((.+)\)[ \t]*(\*)?", RegexOptions.IgnoreCase)]
    private static partial Regex PlanPattern();
}

public sealed record WindowsApp(string PackageName, string FullName, string Title, string Publisher = "", string Version = "",
    string? LogoFile = null, bool Suggested = false);

public static partial class WindowsApps
{
    // Se ocultan porque sin ellas fallan otras partes de Windows.
    private static readonly string[] Protected =
    [
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.SecHealthUI",
        "Microsoft.WindowsTerminal", "MicrosoftWindows.", "Microsoft.Windows.", "Microsoft.UI.", "Microsoft.VCLibs", "Microsoft.NET",
        "Microsoft.WindowsAppRuntime", "Microsoft.HEIFImageExtension", "Microsoft.HEVCVideoExtension", "Microsoft.VP9VideoExtensions",
        "Microsoft.WebpImageExtension", "Microsoft.WebMediaExtensions", "Microsoft.RawImageExtension", "Microsoft.AV1VideoExtension",
        "Microsoft.MicrosoftEdge", "Microsoft.AVCEncoderVideoExtension", "Microsoft.MPEG2VideoExtension", "Microsoft.LanguageExperiencePack",
    ];

    private static readonly Dictionary<string, string> Titles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Clipchamp.Clipchamp"] = "Clipchamp", ["Microsoft.549981C3F5F10"] = "Cortana", ["Microsoft.BingNews"] = "Noticias",
        ["Microsoft.BingWeather"] = "El tiempo", ["Microsoft.BingSearch"] = "Búsqueda de Bing", ["Microsoft.Copilot"] = "Copilot",
        ["Microsoft.GamingApp"] = "Xbox", ["Microsoft.GetHelp"] = "Obtener ayuda", ["Microsoft.Getstarted"] = "Consejos",
        ["Microsoft.MicrosoftOfficeHub"] = "Microsoft 365", ["Microsoft.MicrosoftSolitaireCollection"] = "Solitario",
        ["Microsoft.MicrosoftStickyNotes"] = "Notas rápidas", ["Microsoft.OutlookForWindows"] = "Outlook (nuevo)",
        ["Microsoft.Paint"] = "Paint", ["Microsoft.People"] = "Contactos", ["Microsoft.PowerAutomateDesktop"] = "Power Automate",
        ["Microsoft.ScreenSketch"] = "Recortes", ["Microsoft.Todos"] = "Microsoft To Do", ["Microsoft.Windows.Photos"] = "Fotos",
        ["Microsoft.WindowsAlarms"] = "Reloj", ["Microsoft.WindowsCalculator"] = "Calculadora", ["Microsoft.WindowsCamera"] = "Cámara",
        ["Microsoft.WindowsFeedbackHub"] = "Centro de opiniones", ["Microsoft.WindowsMaps"] = "Mapas",
        ["Microsoft.WindowsNotepad"] = "Bloc de notas", ["Microsoft.WindowsSoundRecorder"] = "Grabadora de sonidos",
        ["Microsoft.Xbox.TCUI"] = "Xbox: componentes sociales", ["Microsoft.XboxGamingOverlay"] = "Xbox Game Bar",
        ["Microsoft.XboxIdentityProvider"] = "Xbox: inicio de sesión", ["Microsoft.XboxSpeechToTextOverlay"] = "Xbox: voz a texto",
        ["Microsoft.YourPhone"] = "Enlace Móvil", ["Microsoft.ZuneMusic"] = "Reproductor multimedia", ["Microsoft.ZuneVideo"] = "Películas y TV",
        ["MicrosoftCorporationII.QuickAssist"] = "Asistencia rápida", ["MSTeams"] = "Microsoft Teams", ["Microsoft.MSPaint"] = "Paint 3D",
        ["Microsoft.WindowsCommunicationsApps"] = "Correo y Calendario",
    };

    // Se pueden quitar sin que falle nada; aun así, solo se marcan cuando la persona lo pide.
    private static readonly string[] SuggestedNames =
    [
        "Clipchamp.Clipchamp", "Microsoft.549981C3F5F10", "Microsoft.BingNews", "Microsoft.BingSearch", "Microsoft.GetHelp", "Microsoft.Getstarted",
        "Microsoft.MicrosoftOfficeHub", "Microsoft.MicrosoftSolitaireCollection", "Microsoft.People", "Microsoft.PowerAutomateDesktop",
        "Microsoft.WindowsFeedbackHub", "Microsoft.WindowsMaps", "Microsoft.ZuneVideo", "Microsoft.MSPaint", "Microsoft.SkypeApp",
        "Microsoft.MixedReality.Portal", "Microsoft.Microsoft3DViewer", "Microsoft.3DBuilder", "king.com.", "McAfee",
    ];

    internal sealed record Raw(string? Name, string? PackageFullName, string? InstallLocation, string? Version);

    public static async Task<IReadOnlyList<WindowsApp>> ListAsync()
    {
        var result = await Shell.PowerShellAsync(
            "ConvertTo-Json -Compress -InputObject @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and " +
            "$_.SignatureKind -ne 'System' -and -not $_.IsResourcePackage } | Select-Object Name, PackageFullName, InstallLocation, @{n='Version';e={[string]$_.Version}})");
        if (result.ExitCode != 0) throw new InvalidOperationException("Windows no ha devuelto la lista de apps. " + result.Error.Trim());
        return Parse(result.Output);
    }

    public static IReadOnlyList<WindowsApp> Parse(string json) =>
        string.IsNullOrWhiteSpace(json) ? [] :
        (Json.Read<List<Raw>>(json) ?? [])
            .Where(r => r.Name is { Length: > 0 } && r.PackageFullName is not null && FullNamePattern().IsMatch(r.PackageFullName))
            .Where(r => Titles.ContainsKey(r.Name!) || !Protected.Any(p => r.Name!.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            .Select(Describe)
            .OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static async Task RemoveAsync(WindowsApp app)
    {
        if (!FullNamePattern().IsMatch(app.FullName)) throw new ArgumentException("Nombre de paquete no válido.");
        var result = await Shell.PowerShellAsync($"Remove-AppxPackage -Package '{app.FullName}'", 300);
        if (result.ExitCode != 0) throw new InvalidOperationException(result.Error.Trim());
    }

    private static WindowsApp Describe(Raw raw)
    {
        var info = string.IsNullOrEmpty(raw.InstallLocation) ? new(null, null, null) : PackageInfo.Read(raw.InstallLocation, raw.Name!, raw.PackageFullName!);
        return new(raw.Name!, raw.PackageFullName!, Titles.GetValueOrDefault(raw.Name!) ?? (info.Title is { } title ? WindowsNames.Translate(title, raw.InstallLocation ?? "") : TitleOf(raw.Name!)), info.Publisher ?? "", raw.Version ?? "",
            info.LogoFile, SuggestedNames.Any(s => raw.Name!.Contains(s, StringComparison.OrdinalIgnoreCase)));
    }

    private static string TitleOf(string name)
    {
        var last = name[(name.IndexOf('.') + 1)..];
        return CamelPattern().Replace(last, " ").Replace('.', ' ');
    }

    [GeneratedRegex(@"^[A-Za-z0-9._~-]+$")] private static partial Regex FullNamePattern();
    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])")] private static partial Regex CamelPattern();
}
