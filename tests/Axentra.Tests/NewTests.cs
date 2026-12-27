using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public sealed class DockMoveTests
{
    [Fact]
    public void Reordering_keeps_the_place_of_what_is_not_shown() =>
        Assert.Equal(["c", "oculto", "a", "b"], DockOrder.Apply(["a", "oculto", "b", "c"], ["C", "a", "b"]).Select(p => p.ToLowerInvariant()));

    [Fact]
    public void An_app_that_is_no_longer_pinned_is_not_added() => Assert.Equal(["b", "a"], DockOrder.Apply(["a", "b"], ["b", "nueva", "a"]));

    private static ScreenRect Rect(int left, int top, int width, int height) => new() { Left = left, Top = top, Right = left + width, Bottom = top + height };

    [Fact]
    public void A_window_keeps_its_place_on_the_other_screen()
    {
        Core.Monitor below = new(Rect(0, 0, 1920, 1080), 1, true), above = new(Rect(-320, -1440, 2560, 1440), 1, false);
        Assert.Equal(Rect(-320 + 2560 - 800, -1440, 800, 600), ScreenPlace.Between(Rect(1120, 0, 800, 600), below, above));
        Assert.Equal(Rect(0, 0, 1920, 1080), ScreenPlace.Between(Rect(-320, -1440, 2560, 1440), above, below));
        // Con otra escala se ve igual de grande.
        Assert.Equal(1200, ScreenPlace.Between(Rect(0, 0, 800, 600), below, above with { Scale = 1.5 }).Width);
    }
}

public sealed class ProcessGroupTests
{
    private static ProcessSample P(int id, string name, string? path, double? cpu, long memory) => new(id, 0, id, name, name, path, memory, cpu, null, 2, false);

    [Fact]
    public void A_group_adds_up_and_is_named_after_the_oldest()
    {
        var groups = ProcessGroup.Of([P(9, "chrome", @"C:\Chrome.exe", 2, 30), P(4, "chrome", @"C:\chrome.exe", 1, 10), P(5, "x", null, null, 1), P(6, "x", null, null, 1), P(7, "solo", @"C:\solo.exe", null, 5)]);
        Assert.Equal(3, groups.Count);
        var (whole, members) = (groups[0].Whole, groups[0].Members);
        Assert.Equal((4, 3.0, 40L, 4, 2), (whole.Id, whole.CpuPercent, whole.MemoryBytes, whole.Threads, members.Count));
        Assert.Null(groups[1].Whole.CpuPercent);
        Assert.Same(groups[2].Members[0], groups[2].Whole);
    }
}

public sealed class CleanPlanTests
{
    [Fact]
    public void Only_what_is_safe_is_cleaned_alone()
    {
        Assert.Contains(CleanPlan.Targets, t => t.Id == "temp");
        Assert.DoesNotContain(CleanPlan.Targets, t => t.IsRecycleBin || t.NeedsAdmin || t.Id is "thumbs" or "wu");
    }

    [Theory, InlineData(1), InlineData(4)]
    public void The_task_runs_on_the_chosen_day_even_if_the_pc_was_off(int weeks)
    {
        var task = System.Xml.Linq.XDocument.Parse(CleanTask.Describe(@"C:\A & B\Axentra.exe", "--limpiar", @"PC\Ana", weeks, new(2026, 12, 27, 20, 0, 0)));
        string Of(string name) => task.Descendants().First(e => e.Name.LocalName == name).Value;
        Assert.Equal(("2026-12-27T12:00:00", $"{weeks}", "true", "LeastPrivilege", "--limpiar"), (Of("StartBoundary"), Of("WeeksInterval"), Of("StartWhenAvailable"), Of("RunLevel"), Of("Arguments")));
        Assert.Contains(task.Descendants(), e => e.Name.LocalName == "Sunday");
    }

    [Theory, InlineData(CleanPlan.Weekly), InlineData(CleanPlan.Monthly)]
    public void Windows_accepts_the_task(string every)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" && OperatingSystem.IsWindows(), "Solo en GitHub");
        var name = $"Axentra prueba {every}";
        Assert.True(CleanTask.Set(name, Environment.ProcessPath!, "--limpiar", every, DateTime.Now.AddDays(1)));
        Assert.True(LogonTask.Exists(name));
        LogonTask.Remove(name);
    }
}
