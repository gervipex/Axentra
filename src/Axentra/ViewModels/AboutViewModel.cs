using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class AboutViewModel : PageViewModel
{
    public override string Title => "Acerca de";
    public override string Subtitle => $"Axentra {typeof(AboutViewModel).Assembly.GetName().Version?.ToString(3)}";

    [RelayCommand]
    private static void OpenCode() =>
        Process.Start(new ProcessStartInfo("https://github.com/gervipex/Axentra") { UseShellExecute = true })?.Dispose();
}
