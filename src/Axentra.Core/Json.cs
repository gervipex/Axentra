using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Axentra.Core;

/// <summary>Cómo se guarda cada archivo, calculado al compilar: abre antes que averiguarlo cada vez que se arranca.</summary>
[JsonSerializable(typeof(RecentApps)), JsonSerializable(typeof(DiskNotes)), JsonSerializable(typeof(List<DiskHealth>), TypeInfoPropertyName = "DiskList"), JsonSerializable(typeof(WallpaperColor)), JsonSerializable(typeof(SlowLog)), JsonSerializable(typeof(NoticeNotes)), JsonSerializable(typeof(BannerNotes)), JsonSerializable(typeof(Reminders)), JsonSerializable(typeof(WidgetSettings)), JsonSerializable(typeof(CleanPlan)), JsonSerializable(typeof(CalmSettings)), JsonSerializable(typeof(DelayedStart))]
[JsonSerializable(typeof(DockSettings)), JsonSerializable(typeof(LauncherSettings)), JsonSerializable(typeof(ShortcutSettings)), JsonSerializable(typeof(SpotlightSettings)), JsonSerializable(typeof(MissionSettings)), JsonSerializable(typeof(KeySettings)), JsonSerializable(typeof(AppSettings)), JsonSerializable(typeof(AppUse)), JsonSerializable(typeof(OldFrames)), JsonSerializable(typeof(LoginTime)), JsonSerializable(typeof(ReviewNotes))]
[JsonSerializable(typeof(HardwareInfo)), JsonSerializable(typeof(HardwareInfo.Raw), TypeInfoPropertyName = "HardwareRaw"), JsonSerializable(typeof(HardwareInfo.Known), TypeInfoPropertyName = "HardwareKnown")]
[JsonSerializable(typeof(WindowsColors.Saved), TypeInfoPropertyName = "SavedColors"), JsonSerializable(typeof(UpdatePolicies.Saved), TypeInfoPropertyName = "SavedPolicies")]
[JsonSerializable(typeof(Dictionary<string, TweakService.Saved>), TypeInfoPropertyName = "SavedTweaks"), JsonSerializable(typeof(HashSet<string>))]
[JsonSerializable(typeof(List<WindowsApps.Raw>), TypeInfoPropertyName = "RawApps"), JsonSerializable(typeof(UpdateService.Release))]
internal partial class JsonTypes : JsonSerializerContext;

internal static class Json
{
    private static readonly JsonTypes Types = new(new JsonSerializerOptions { WriteIndented = true });
    private static JsonTypeInfo<T> Of<T>() => (JsonTypeInfo<T>)Types.GetTypeInfo(typeof(T))!;

    public static T? Read<T>(string text) => JsonSerializer.Deserialize(text, Of<T>());
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Of<T>());
}
