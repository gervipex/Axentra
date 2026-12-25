namespace Axentra.Core;

public static class TweakCatalog
{
    private const string Cv = @"Software\Microsoft\Windows\CurrentVersion";
    private const string Advanced = Cv + @"\Explorer\Advanced";
    private const string Content = Cv + @"\ContentDeliveryManager";
    private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\";
    private const string PolicyMachine = @"SOFTWARE\Policies\Microsoft\Windows";

    private static RegSetting User(string path, string name, object value, object? windowsDefault = null) =>
        new(Hive.User, path, name, value, windowsDefault);
    private static RegSetting Machine(string path, string name, object value, object? windowsDefault = null) =>
        new(Hive.Machine, path, name, value, windowsDefault);

    public static IReadOnlyList<Tweak> Privacy { get; } =
    [
        new("diagtrack", "Desactivar el servicio de telemetría (DiagTrack)",
            "Detiene «Experiencias del usuario y telemetría asociadas», el servicio que envía datos de uso a Microsoft.",
            [Machine(ServiceKey + "DiagTrack", "Start", 4, 2)], Service: "DiagTrack", Group: "Telemetría y diagnóstico"),
        new("wap-push", "Desactivar el servicio WAP Push",
            "Servicio auxiliar que mueve mensajes de telemetría. Déjalo activo si tu empresa administra este PC.",
            [Machine(ServiceKey + "dmwappushservice", "Start", 4, 3)], Service: "dmwappushservice", Group: "Telemetría y diagnóstico"),
        new("telemetry", "Limitar los datos de diagnóstico",
            "Envía a Microsoft solo los datos obligatorios. Windows Home y Pro no permiten desactivarlos del todo.",
            [Machine(PolicyMachine + @"\DataCollection", "AllowTelemetry", 1)], Group: "Telemetría y diagnóstico"),
        new("telemetry-tasks", "Desactivar las tareas programadas de telemetría",
            "Tareas que recopilan inventario de apps, uso del disco y datos del programa de mejora.",
            [], RequiresAdmin: true, Tasks:
            [
                @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
                @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
                @"\Microsoft\Windows\Autochk\Proxy",
                @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
                @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
                @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
            ], Group: "Telemetría y diagnóstico"),
        new("ceip", "Salir del programa de mejora (CEIP)",
            "Desactiva la participación en el programa de mejora y el inventario de aplicaciones.",
            [Machine(@"SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0),
             Machine(PolicyMachine + @"\AppCompat", "AITEnable", 0),
             Machine(PolicyMachine + @"\AppCompat", "DisableInventory", 1)], Group: "Telemetría y diagnóstico"),
        new("tailored", "Desactivar las experiencias personalizadas",
            "Microsoft no usa tus datos de diagnóstico para consejos, anuncios y recomendaciones.",
            [User(Cv + @"\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)], Group: "Telemetría y diagnóstico"),
        new("activity", "Desactivar el historial de actividad",
            "Windows no guarda ni envía el historial de archivos y apps que has usado.",
            [Machine(PolicyMachine + @"\System", "PublishUserActivities", 0),
             Machine(PolicyMachine + @"\System", "UploadUserActivities", 0)], Group: "Telemetría y diagnóstico"),
        new("inking", "No aprender de lo que escribes",
            "Windows deja de guardar tu forma de escribir y los nombres de tus contactos para las sugerencias.",
            [User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1, 0),
             User(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1, 0),
             User(@"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0, 1),
             User(@"Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, 1)], Group: "Telemetría y diagnóstico"),
        new("feedback", "No pedir opiniones",
            "Windows deja de mostrar encuestas y solicitudes de comentarios.",
            [User(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)], Group: "Telemetría y diagnóstico"),
        new("error-reports", "No enviar informes de errores",
            "Los fallos de tus programas no se envían a Microsoft. Puede dificultar que te den soporte.",
            [Machine(@"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1)], Recommended: false, Group: "Telemetría y diagnóstico"),
        new("ad-id", "Desactivar el identificador de publicidad",
            "Las apps dejan de usar un identificador común para mostrarte anuncios personalizados.",
            [User(Cv + @"\AdvertisingInfo", "Enabled", 0, 1)], Group: "Publicidad y sugerencias"),
        new("suggestions", "Quitar sugerencias y apps promocionadas",
            "Quita los consejos de Windows, las sugerencias en Configuración y la instalación silenciosa de apps recomendadas.",
            [
                User(Content, "SilentInstalledAppsEnabled", 0, 1),
                User(Content, "SystemPaneSuggestionsEnabled", 0, 1),
                User(Content, "SubscribedContent-338388Enabled", 0, 1),
                User(Content, "SubscribedContent-338389Enabled", 0, 1),
                User(Content, "SubscribedContent-338393Enabled", 0, 1),
                User(Content, "SubscribedContent-353694Enabled", 0, 1),
                User(Content, "SubscribedContent-353696Enabled", 0, 1),
            ], Group: "Publicidad y sugerencias"),
        new("start-recs", "Quitar recomendaciones del menú Inicio",
            "El menú Inicio deja de mostrar consejos, accesos directos y apps nuevas recomendadas.",
            [User(Advanced, "Start_IrisRecommendations", 0, 1)], Group: "Publicidad y sugerencias"),
        new("explorer-ads", "Quitar avisos del Explorador de archivos",
            "Desactiva los avisos de proveedores como OneDrive dentro del Explorador.",
            [User(Advanced, "ShowSyncProviderNotifications", 0, 1)], Group: "Publicidad y sugerencias"),
        new("lock-tips", "Quitar consejos de la pantalla de bloqueo",
            "La pantalla de bloqueo deja de mostrar datos curiosos, consejos y anuncios.",
            [User(Content, "RotatingLockScreenOverlayEnabled", 0, 1), User(Content, "SubscribedContent-338387Enabled", 0, 1)], Group: "Publicidad y sugerencias"),
        new("welcome", "Quitar la pantalla de novedades",
            "Windows deja de enseñar sus novedades después de actualizarse.",
            [User(Content, "SubscribedContent-310093Enabled", 0, 1)], Group: "Publicidad y sugerencias"),
        new("finish-setup", "No insistir en terminar de configurar el PC",
            "Quita la pantalla que ofrece OneDrive, Microsoft 365 y otros servicios al iniciar sesión.",
            [User(Cv + @"\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1)], Group: "Publicidad y sugerencias"),
        new("web-search", "Quitar resultados web de la búsqueda",
            "La búsqueda de Inicio muestra solo lo que hay en tu PC, sin enviar lo que escribes a Bing.",
            [User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)],
            RequiresAdmin: true, NeedsSignOut: true, Group: "Búsqueda e inteligencia artificial"),
        new("search-highlights", "Quitar los destacados de la búsqueda",
            "La búsqueda deja de mostrar dibujos, noticias y efemérides de internet.",
            [User(Cv + @"\SearchSettings", "IsDynamicSearchBoxEnabled", 0, 1)], Group: "Búsqueda e inteligencia artificial"),
        new("cloud-search", "No buscar en tus cuentas en la nube",
            "La búsqueda no mira en OneDrive, Outlook ni otros servicios de tus cuentas.",
            [User(Cv + @"\SearchSettings", "IsMSACloudSearchEnabled", 0, 1), User(Cv + @"\SearchSettings", "IsAADCloudSearchEnabled", 0, 1)], Group: "Búsqueda e inteligencia artificial"),
        new("recall", "Desactivar las capturas de Recall",
            "En equipos Copilot+, impide que Windows guarde capturas de lo que haces.",
            [Machine(PolicyMachine + @"\WindowsAI", "DisableAIDataAnalysis", 1)], Group: "Búsqueda e inteligencia artificial"),
        new("track-apps", "No registrar qué apps abres",
            "Windows deja de contar las apps que abres para ordenar Inicio y la búsqueda.",
            [User(Advanced, "Start_TrackProgs", 0, 1)], Group: "Apps y permisos"),
        new("language", "No compartir tu idioma con las webs",
            "Las páginas web no pueden leer tu lista de idiomas de Windows.",
            [User(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1)], Group: "Apps y permisos"),
        new("speech", "Desactivar el reconocimiento de voz en línea",
            "Tu voz no se envía a Microsoft. El dictado por voz de Windows deja de funcionar.",
            [User(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0)], Group: "Apps y permisos"),
        new("p2p-updates", "No compartir actualizaciones con otros PC",
            "Tu conexión no se usa para enviar partes de actualizaciones a equipos de internet.",
            [Machine(PolicyMachine + @"\DeliveryOptimization", "DODownloadMode", 0)], Group: "Apps y permisos"),
        new("location", "Desactivar la ubicación",
            "Ninguna app puede saber dónde estás. También afecta a Mapas, El tiempo y Encontrar mi dispositivo.",
            [Machine(Cv + @"\CapabilityAccessManager\ConsentStore\location", "Value", "Deny", "Allow")], Recommended: false, Group: "Apps y permisos"),
    ];

    public static IReadOnlyList<Tweak> Keyboard { get; } =
    [
        new("sticky-keys", "Quitar el aviso de teclas especiales",
            "Pulsar Mayús cinco veces deja de abrir ese aviso.",
            [User(@"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510")], NeedsSignOut: true),
        new("filter-keys", "Quitar el aviso de teclas de filtro",
            "Mantener pulsada la tecla Mayús derecha deja de abrir ese aviso.",
            [User(@"Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126")], NeedsSignOut: true),
        new("print-screen", "Impr Pant copia la pantalla directamente",
            "La tecla copia la pantalla entera sin abrir Recortes.",
            [User(@"Control Panel\Keyboard", "PrintScreenKeyForSnippingEnabled", 0, 1)], NeedsSignOut: true),
        new("key-delay", "Repetir antes al mantener una tecla",
            "Reduce al mínimo la espera antes de que una tecla empiece a repetirse.",
            [User(@"Control Panel\Keyboard", "KeyboardDelay", "0", "1")], NeedsSignOut: true),
    ];

    /// <summary>Todos los ajustes que se pueden deshacer a la vez.</summary>
    public static IEnumerable<Tweak> All => Privacy.Concat(Performance).Concat(Keyboard);

    public static IReadOnlyList<Tweak> Performance { get; } =
    [
        new("transparency", "Desactivar transparencias",
            "Menos trabajo para la gráfica. Se nota sobre todo en equipos modestos.",
            [User(Cv + @"\Themes\Personalize", "EnableTransparency", 0, 1)]),
        new("window-animations", "Desactivar animaciones de ventanas",
            "Las ventanas se abren y se minimizan sin animación.",
            [User(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1")], NeedsSignOut: true),
        new("taskbar-animations", "Desactivar animaciones de la barra de tareas",
            "La barra de tareas responde sin efectos.",
            [User(Advanced, "TaskbarAnimations", 0, 1)], NeedsSignOut: true),
        new("game-dvr", "Desactivar la grabación de juegos en segundo plano",
            "Libera recursos mientras juegas. No podrás grabar con la Xbox Game Bar.",
            [User(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
             User(Cv + @"\GameDVR", "AppCaptureEnabled", 0, 1)]),
    ];
}
