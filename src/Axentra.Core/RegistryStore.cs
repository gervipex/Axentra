using Microsoft.Win32;

namespace Axentra.Core;

public enum Hive { User, Machine }

/// <summary>Acceso mínimo al registro, separado para poder probar la lógica sin tocar el sistema.</summary>
public interface IRegistryStore
{
    object? Get(Hive hive, string path, string name);
    void Set(Hive hive, string path, string name, object value);
    void Delete(Hive hive, string path, string name);
    IReadOnlyList<string> ValueNames(Hive hive, string path);
    IReadOnlyList<string> SubKeys(Hive hive, string path);
    bool KeyExists(Hive hive, string path);
}

public sealed class WindowsRegistryStore : IRegistryStore
{
    private static RegistryKey Root(Hive hive) => hive == Hive.User ? Registry.CurrentUser : Registry.LocalMachine;

    public object? Get(Hive hive, string path, string name)
    {
        using var key = Root(hive).OpenSubKey(path);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    public void Set(Hive hive, string path, string name, object value)
    {
        using var key = Root(hive).CreateSubKey(path, writable: true);
        var kind = value switch
        {
            int => RegistryValueKind.DWord,
            byte[] => RegistryValueKind.Binary,
            string => RegistryValueKind.String,
            _ => throw new ArgumentException($"Tipo no admitido: {value.GetType().Name}", nameof(value)),
        };
        key.SetValue(name, value, kind);
    }

    public void Delete(Hive hive, string path, string name)
    {
        using var key = Root(hive).OpenSubKey(path, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public IReadOnlyList<string> ValueNames(Hive hive, string path)
    {
        using var key = Root(hive).OpenSubKey(path);
        return key?.GetValueNames() ?? [];
    }

    public IReadOnlyList<string> SubKeys(Hive hive, string path)
    {
        using var key = Root(hive).OpenSubKey(path);
        return key?.GetSubKeyNames() ?? [];
    }

    public bool KeyExists(Hive hive, string path)
    {
        using var key = Root(hive).OpenSubKey(path);
        return key is not null;
    }
}
