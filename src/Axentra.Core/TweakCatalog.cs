namespace Axentra.Core;

public static class TweakCatalog
{
    private const string Cv = @"Software\Microsoft\Windows\CurrentVersion";
    private const string Advanced = Cv + @"\Explorer\Advanced";
    private const string Content = Cv + @"\ContentDeliveryManager";
    private const string PolicyMachine = @"SOFTWARE\Policies\Microsoft\Windows";

    private static RegSetting User(string path, string name, object value, object? windowsDefault = null) =>
        new(Hive.User, path, name, value, windowsDefault);
    private static RegSetting Machine(string path, string name, object value) =>
        new(Hive.Machine, path, name, value);

    public static IReadOnlyList<Tweak> Privacy { get; } =
    [
        new("ad-id", "Desactivar el identificador de publicidad",
            "Las apps dejan de usar un identificador común para mostrarte anuncios personalizados.",
            [User(Cv + @"\AdvertisingInfo", "Enabled", 0, 1)]),
        new("tailored", "Desactivar las experiencias personalizadas",
            "Microsoft no usa tus datos de diagnóstico para consejos, anuncios y recomendaciones.",
            [User(Cv + @"\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)]),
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
            ]),
        new("start-recs", "Quitar recomendaciones del menú Inicio",
            "El menú Inicio deja de mostrar consejos, accesos directos y apps nuevas recomendadas.",
            [User(Advanced, "Start_IrisRecommendations", 0, 1)]),
        new("explorer-ads", "Quitar avisos del Explorador de archivos",
            "Desactiva los avisos de proveedores como OneDrive dentro del Explorador.",
            [User(Advanced, "ShowSyncProviderNotifications", 0, 1)]),
        new("track-apps", "No registrar qué apps abres",
            "Windows deja de contar las apps que abres para ordenar Inicio y la búsqueda.",
            [User(Advanced, "Start_TrackProgs", 0, 1)]),
        new("language", "No compartir tu idioma con las webs",
            "Las páginas web no pueden leer tu lista de idiomas de Windows.",
            [User(@"Control Panel\International\User Profile", "HttpAcceptLanguageOptOut", 1)]),
        new("feedback", "No pedir opiniones",
            "Windows deja de mostrar encuestas y solicitudes de comentarios.",
            [User(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)]),
        new("web-search", "Quitar resultados web de la búsqueda",
            "La búsqueda de Inicio muestra solo lo que hay en tu PC, sin enviar lo que escribes a Bing.",
            [User(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)],
            RequiresAdmin: true, NeedsSignOut: true),
        new("activity", "Desactivar el historial de actividad",
            "Windows no guarda ni envía el historial de archivos y apps que has usado.",
            [Machine(PolicyMachine + @"\System", "PublishUserActivities", 0),
             Machine(PolicyMachine + @"\System", "UploadUserActivities", 0)]),
        new("telemetry", "Limitar los datos de diagnóstico",
            "Envía a Microsoft solo los datos obligatorios. Windows Home y Pro no permiten desactivarlos del todo.",
            [Machine(PolicyMachine + @"\DataCollection", "AllowTelemetry", 1)]),
        new("recall", "Desactivar las capturas de Recall",
            "En equipos Copilot+, impide que Windows guarde capturas de lo que haces.",
            [Machine(PolicyMachine + @"\WindowsAI", "DisableAIDataAnalysis", 1)]),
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
