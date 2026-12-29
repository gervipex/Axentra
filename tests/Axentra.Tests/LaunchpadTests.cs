using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

/// <summary>Carpetas, categorías y búsqueda del lanzador.</summary>
public sealed class LaunchpadTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("axentra").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private static LauncherSettings With(params string[] order) => new() { Order = [.. order], UsedOrder = [.. order] };

    [Fact]
    public void A_folder_takes_the_place_of_the_app_it_is_dropped_on()
    {
        var settings = With("a", "b", "c", "d");
        var folder = LauncherFolders.Create(settings, "c", "A", "Juegos");
        Assert.Equal(["b", folder.Key, "d"], settings.Order);
        Assert.Equal(settings.Order, settings.UsedOrder);
        Assert.Equal(["c", "A"], folder.Items);
        Assert.True(LauncherFolders.IsFolder(folder.Key));
    }

    [Fact]
    public void An_app_is_only_in_one_folder()
    {
        var settings = With("a", "b", "c", "d", "e", "f");
        var one = LauncherFolders.Create(settings, "a", "b", "Uno");
        LauncherFolders.Add(settings, one.Key, "c");
        var two = LauncherFolders.Create(settings, "d", "e", "Dos");
        LauncherFolders.Add(settings, two.Key, "c");
        LauncherFolders.Add(settings, two.Key, "C"); // ya está
        Assert.Equal(["a", "b"], one.Items);
        Assert.Equal(["d", "e", "c"], two.Items);
        Assert.Equal([one.Key, two.Key, "f"], settings.Order);
        LauncherFolders.Add(settings, two.Key, "a"); // la otra se queda con una sola y se deshace
        Assert.Equal(["b", two.Key, "f"], settings.Order);
        Assert.Equal(two, Assert.Single(settings.Folders));
    }

    [Fact]
    public void Taking_out_leaves_the_app_beside_and_the_last_one_undoes_the_folder()
    {
        var settings = With("a", "b", "c", "d");
        var folder = LauncherFolders.Create(settings, "a", "b", "Uno");
        LauncherFolders.Add(settings, folder.Key, "c");
        LauncherFolders.TakeOut(settings, folder.Key, "b");
        Assert.Equal([folder.Key, "b", "d"], settings.Order);
        LauncherFolders.TakeOut(settings, folder.Key, "no está");
        Assert.Equal(["a", "c"], folder.Items);
        LauncherFolders.TakeOut(settings, folder.Key, "a");
        Assert.Equal(["c", "a", "b", "d"], settings.Order);
        Assert.Empty(settings.Folders);
    }

    [Fact]
    public void Undoing_a_folder_loses_nothing()
    {
        var settings = With("a", "b", "c");
        var folder = LauncherFolders.Create(settings, "b", "c", "Uno");
        LauncherFolders.Rename(settings, folder.Key, "  Trabajo ");
        Assert.Equal("Trabajo", folder.Name);
        LauncherFolders.Rename(settings, folder.Key, " ");
        Assert.Equal("Trabajo", folder.Name);
        LauncherFolders.Dissolve(settings, folder.Key);
        Assert.Equal(["a", "b", "c"], settings.Order);
        Assert.Empty(settings.Folders);
    }

    [Fact]
    public void What_was_saved_before_the_folders_is_kept_and_the_folders_are_saved()
    {
        var file = Path.Combine(_root, "lanzador.json");
        File.WriteAllText(file, """{"Enabled":true,"Columns":9,"Order":["a","b","c"],"Hidden":["z"],"Shows":"todas","IsByName":true,"HasMacGrid":true}""");
        SharedFile.Change<LauncherSettings>(file, s => LauncherFolders.Create(s, "a", "b", "Juegos"));
        SharedFile.Change<LauncherSettings>(file, s => s.Kinds["c"] = AppCategories.Games);
        var saved = SharedFile.Load<LauncherSettings>(file);
        Assert.Equal((true, 9, "z", LauncherSettings.Everything), (saved.Enabled, saved.Columns, Assert.Single(saved.Hidden), saved.Mode));
        Assert.Equal((100, LauncherSettings.NormalBlur, 100, true, false), (saved.Spacing, saved.Blur, saved.Speed, saved.ShowsKinds, saved.KeepsDock)); // como se veía
        Assert.Equal(["a", "b"], Assert.Single(saved.Folders).Items);
        Assert.Equal([saved.Folders[0].Key, "c"], saved.Order);
        Assert.Equal(AppCategories.Games, saved.Kinds["c"]);
    }

    [Theory]
    [InlineData("Google Chrome", AppCategories.Internet)] [InlineData("WhatsApp", AppCategories.Internet)] [InlineData("Spotify", AppCategories.Leisure)]
    [InlineData("Word", AppCategories.Office)] [InlineData("Visual Studio Code", AppCategories.Office)] [InlineData("Steam", AppCategories.Games)]
    [InlineData("EA", AppCategories.Games)] [InlineData("EA SPORTS FC 26", AppCategories.Games)] [InlineData("Un programa cualquiera", "")] [InlineData("Teams", AppCategories.Internet)]
    public void Categories_come_from_the_name(string name, string kind) => Assert.Equal(kind, AppCategories.Of(new(name, @"C:\x\" + name + ".exe")));

    [Fact]
    public void Games_are_known_by_their_folder() => Assert.Equal(AppCategories.Games, AppCategories.Of(new("Aventura", @"D:\SteamLibrary\steamapps\common\Aventura\a.exe")));

    [Fact]
    public void System_apps_are_of_the_system()
    {
        Assert.Equal(AppCategories.System, AppCategories.Of(new("Configuración", StoreApps.Prefix + "windows.immersivecontrolpanel_cw5n1h2txyewy!x")));
        Assert.Equal(AppCategories.Leisure, AppCategories.Of(new("Fotos", StoreApps.Prefix + "Microsoft.Windows.Photos_8wekyb3d8bbwe!App")));
    }

    [Fact]
    public void Search_finds_by_part_initials_program_and_category_the_best_first()
    {
        static int Score(string name, string search, string file = "", string kind = "") => AppSearch.Score(new(name, "x"), AppSearch.Plain(search), file, kind);
        Assert.True(Score("Visual Studio Code", "visual") > Score("Visual Studio Code", "code"));
        Assert.True(Score("Visual Studio Code", "code") > Score("Visual Studio Code", "vsc"));
        Assert.True(Score("Visual Studio Code", "vsc") > Score("Visual Studio Code", "tudio"));
        Assert.True(Score("Word", "winw", "WINWORD") > Score("Word", "ofic", "WINWORD", "Oficina"));
        Assert.True(Score("Word", "ofic", "WINWORD", "Oficina") > 0);
        Assert.True(Score("Configuración", "CONFIGURACION") == 100);
        Assert.True(Score("Configuración", "settings") > 0); // también en inglés
        Assert.True(Score("Google Chrome", "chrome google") > 0);
        Assert.Equal(0, Score("Word", "excel", "WINWORD", "Oficina"));
    }

    [Fact]
    public void Starting_with_Windows_is_turned_off_and_never_deleted()
    {
        var (startup, menu) = (Path.Combine(_root, "Inicio"), Path.Combine(_root, "menu"));
        Directory.CreateDirectory(menu);
        var link = Path.Combine(menu, "Música.url");
        File.WriteAllText(link, "acceso");
        var with = new StartsWith(new StartupService(new FakeRegistry(), startup, Path.Combine(_root, "comun")), startup);
        var app = new LaunchItem("Música", link);
        Assert.False(with.Has(app));
        with.Set(app, true);
        Assert.True(with.Has(app));
        Assert.True(File.Exists(Path.Combine(startup, "Música.url")));
        with.Set(app, false);
        Assert.False(with.Has(app));
        Assert.True(File.Exists(Path.Combine(startup, "Música.url")));
        with.Set(app, true);
        Assert.True(with.Has(app));
    }
}
