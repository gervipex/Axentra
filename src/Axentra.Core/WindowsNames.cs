using System.Globalization;

namespace Axentra.Core;

/// <summary>Nombre en español de las apps que vienen con Windows, que a veces lo traen en inglés.</summary>
public static class WindowsNames
{
    private static readonly Dictionary<string, string> Spanish = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Settings"] = "Configuración", ["File Explorer"] = "Explorador de archivos", ["Windows Explorer"] = "Explorador de archivos", ["Calculator"] = "Calculadora", ["Notepad"] = "Bloc de notas", ["Photos"] = "Fotos",
        ["Camera"] = "Cámara", ["Clock"] = "Reloj", ["Alarms & Clock"] = "Reloj", ["Snipping Tool"] = "Recortes", ["Task Manager"] = "Administrador de tareas",
        ["Control Panel"] = "Panel de control", ["Weather"] = "El tiempo", ["News"] = "Noticias", ["Mail"] = "Correo", ["Calendar"] = "Calendario", ["Maps"] = "Mapas", ["People"] = "Contactos",
        ["Sound Recorder"] = "Grabadora de sonidos", ["Voice Recorder"] = "Grabadora de sonidos", ["Sticky Notes"] = "Notas rápidas", ["Media Player"] = "Reproductor multimedia",
        ["Windows Media Player Legacy"] = "Reproductor de Windows Media", ["Movies & TV"] = "Películas y TV", ["Phone Link"] = "Enlace Móvil", ["Feedback Hub"] = "Centro de opiniones",
        ["Get Help"] = "Obtener ayuda", ["Tips"] = "Recomendaciones", ["Get Started"] = "Introducción", ["Windows Security"] = "Seguridad de Windows", ["Quick Assist"] = "Asistencia rápida",
        ["Windows Backup"] = "Copias de seguridad de Windows", ["Run"] = "Ejecutar", ["Command Prompt"] = "Símbolo del sistema", ["Character Map"] = "Mapa de caracteres",
        ["Magnifier"] = "Lupa", ["Narrator"] = "Narrador", ["On-Screen Keyboard"] = "Teclado en pantalla", ["Voice Access"] = "Acceso por voz", ["Live Captions"] = "Subtítulos en directo",
        ["Remote Desktop Connection"] = "Conexión a Escritorio remoto", ["Steps Recorder"] = "Grabación de acciones de usuario", ["Windows Fax and Scan"] = "Fax y escáner de Windows",
        ["Administrative Tools"] = "Herramientas administrativas", ["Windows Tools"] = "Herramientas de Windows", ["Disk Cleanup"] = "Liberador de espacio en disco",
        ["Defragment and Optimize Drives"] = "Desfragmentar y optimizar unidades", ["Event Viewer"] = "Visor de eventos", ["Resource Monitor"] = "Monitor de recursos",
        ["System Configuration"] = "Configuración del sistema", ["System Information"] = "Información del sistema", ["Task Scheduler"] = "Programador de tareas", ["Services"] = "Servicios",
        ["Computer Management"] = "Administración de equipos", ["Registry Editor"] = "Editor del Registro", ["Performance Monitor"] = "Monitor de rendimiento",
        ["Component Services"] = "Servicios de componentes", ["Local Security Policy"] = "Directiva de seguridad local", ["Print Management"] = "Administración de impresión",
        ["ODBC Data Sources (32-bit)"] = "Orígenes de datos ODBC (32 bits)", ["ODBC Data Sources (64-bit)"] = "Orígenes de datos ODBC (64 bits)", ["iSCSI Initiator"] = "Iniciador iSCSI",
        ["Windows Defender Firewall with Advanced Security"] = "Firewall de Windows con seguridad avanzada", ["Security Configuration Management"] = "Administración de la configuración de seguridad",
        ["Memory Diagnostics Tool"] = "Diagnóstico de memoria", ["Windows Memory Diagnostic"] = "Diagnóstico de memoria", ["RecoveryDrive"] = "Unidad de recuperación", ["Recovery Drive"] = "Unidad de recuperación",
        ["dfrgui"] = "Desfragmentar y optimizar unidades", ["Speech Recognition"] = "Reconocimiento de voz", ["Windows Speech Recognition"] = "Reconocimiento de voz",
        // Ventanas sueltas de Windows, que salen en el dock mientras están abiertas.
        ["File Picker UI Host"] = "Elegir un archivo", ["Pick an app"] = "Elegir una app", ["Open With"] = "Abrir con", ["Credential Manager UI Host"] = "Credenciales de Windows",
        ["Windows host process (Rundll32)"] = "Herramienta de Windows", ["Microsoft Management Console"] = "Consola de administración", ["Windows Problem Reporting"] = "Informe de errores de Windows",
        ["Windows® installer"] = "Instalador de Windows", ["Windows Installer"] = "Instalador de Windows", ["Print Queue"] = "Cola de impresión",
        ["Windows Control Panel"] = "Panel de control", ["Consent UI for administrative applications"] = "Permiso de administrador", ["System Settings"] = "Configuración",
        ["Change Computer Performance Settings"] = "Opciones de rendimiento", ["Advanced User Accounts Control Panel"] = "Cuentas de usuario", ["Color Control Panel"] = "Administración del color",
        ["Windows Mobility Center"] = "Centro de movilidad", ["Device Pairing Application"] = "Emparejar un dispositivo", ["Device Eject"] = "Quitar hardware con seguridad",
        ["Xbox Game Bar"] = "Barra de juegos de Xbox", ["Game Bar"] = "Barra de juegos", ["Solitaire & Casual Games"] = "Solitario y juegos casuales",
    };

    /// <summary>Solo cambia el de las apps de Windows: otro programa puede llamarse igual.</summary>
    public static LaunchItem Translate(LaunchItem item) => Spanish.TryGetValue(item.Name, out var name) && (Apps.WindowsAppOf(item.Path) is not null || Apps.IsSystem(item)) ? item with { Name = name } : item;

    /// <summary>Lo mismo con el nombre que trae un archivo o una carpeta de Windows.</summary>
    public static string Translate(string name, string path)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var isWindows = windows.Length > 0 && path.StartsWith(windows + @"\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\WindowsApps\Microsoft", StringComparison.OrdinalIgnoreCase);
        return isWindows && Spanish.TryGetValue(name.Trim(), out var spanish) ? spanish : name;
    }

    /// <summary>La búsqueda la encuentra por su nombre en español o en inglés, con acentos o sin ellos.</summary>
    public static bool Matches(LaunchItem item, string search) => Has(item.Name, search) || Spanish.Any(p => p.Value == item.Name && Has(p.Key, search));

    private static bool Has(string name, string search) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, search, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
