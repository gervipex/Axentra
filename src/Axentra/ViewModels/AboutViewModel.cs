using System.Diagnostics;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class AboutViewModel : PageViewModel
{
    public override string Title => "Acerca de";
    public override string Subtitle => MainViewModel.VersionText;

    [RelayCommand]
    private static void OpenCode() =>
        Process.Start(new ProcessStartInfo("https://github.com/gervipex/Axentra") { UseShellExecute = true })?.Dispose();
}
