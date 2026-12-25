namespace Axentra;

/// <summary>Trazos de 20 × 20 para los iconos de la interfaz.</summary>
public static class Icons
{
    public const string Home = "M3,10 L10,3.5 L17,10 M5,8.5 V16.5 H15 V8.5";
    public const string Pulse = "M5,3 H15 A2,2 0 0 1 17,5 V15 A2,2 0 0 1 15,17 H5 A2,2 0 0 1 3,15 V5 A2,2 0 0 1 5,3 M5.5,10.5 H7.5 L9,7 L11,13 L12.5,10.5 H14.5";
    public const string Windows = "M7,3 H17 V11 H7 Z M7,8 H3 V16.5 H13 V11";
    public const string Trash = "M3.5,5.5 H16.5 M8,5.5 V3 H12 V5.5 M5,5.5 L6,17 H14 L15,5.5 M8.5,8.5 V14 M11.5,8.5 V14";
    public const string Shield = "M10,2.5 L16.5,5 V10 C16.5,14 13.5,16.5 10,17.5 C6.5,16.5 3.5,14 3.5,10 V5 Z";
    public const string List = "M3,4 H6 V7 H3 Z M3,13 H6 V16 H3 Z M9.5,5.5 H17 M9.5,14.5 H17 M3,10 H6 M9.5,10 H17";
    public const string Power = "M10,2.5 V9.5 M6,5 A7,7 0 1 0 14,5";
    public const string Grid = "M3,3 H8.5 V8.5 H3 Z M11.5,3 H17 V8.5 H11.5 Z M3,11.5 H8.5 V17 H3 Z M11.5,11.5 H17 V17 H11.5 Z";
    public const string Keyboard = "M2.5,5 H17.5 V15 H2.5 Z M5.5,8 H6 M8.5,8 H9 M11.5,8 H12 M14.5,8 H15 M6.5,12 H13.5";
    public const string Sliders = "M3,6 H10 M14,6 H17 M12,4 V8 M3,14 H6 M10,14 H17 M8,12 V16";
    public const string Info = "M10,2.5 A7.5,7.5 0 1 1 9.99,2.5 M10,9 V14 M10,6 V6.5";
    public const string Folder = "M2.5,5 H8 L9.5,7 H17.5 V16 H2.5 Z";
    public const string Picture = "M3,4 H17 V16 H3 Z M3,14 L8,9.5 L11.5,13 L13.5,11 L17,14 M13,7 V7.5";
    public const string Alert = "M10,3 L18,16.5 H2 Z M10,8 V12 M10,14 V14.3";
    public const string Refresh = "M16.5,8 A7,7 0 0 0 4,6 M4,3 V6.5 H7.5 M3.5,12 A7,7 0 0 0 16,14 M16,17 V13.5 H12.5";
    public const string Download = "M10,3 V13 M6,9.5 L10,13.5 L14,9.5 M4,17 H16";
    public const string Globe = "M10,2.5 A7.5,7.5 0 1 1 9.99,2.5 M2.5,10 H17.5 M10,2.5 C6,6.5 6,13.5 10,17.5 C14,13.5 14,6.5 10,2.5";

    public static string ForTarget(string id) => id switch
    {
        "bin" => Trash, "thumbs" => Picture, "crash" => Alert, "wu" => Refresh, "delivery" => Download,
        "inet" or "chrome" or "edge" or "firefox" => Globe, _ => Folder,
    };
}
