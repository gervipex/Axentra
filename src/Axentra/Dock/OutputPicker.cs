using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Axentra.Controls;
using Axentra.Core;

namespace Axentra.Dock;

/// <summary>Un botón por cada salida de sonido, para cambiar de una a otra con un clic. Con una sola no se enseña.</summary>
public sealed class OutputPicker : UniformGrid
{
    private IReadOnlyList<AudioOutput> _shown = [];
    private bool _reading;

    public OutputPicker() => (Columns, ColumnSpacing, RowSpacing, IsVisible) = (2, 8, 8, false);

    public async void Refresh()
    {
        if (_reading) return;
        _reading = true;
        var outputs = await Task.Run(Volume.Outputs);
        _reading = false;
        if (outputs.SequenceEqual(_shown)) return;
        _shown = outputs;
        Fill();
    }

    private async void Use(AudioOutput output)
    {
        if (output.IsCurrent) return;
        // Si Windows no deja cambiarlo desde aquí, se elige en su página.
        if (!await Task.Run(() => Volume.Use(output))) Desktop.OpenSettings("ms-settings:sound");
        Refresh();
    }

    private void Fill()
    {
        IsVisible = _shown.Count > 1;
        Children.Clear();
        var names = AudioOutput.ShortNames([.. _shown.Select(o => o.Name)]);
        // Dos van juntas en una fila; con más, cada una en su botón.
        Columns = _shown.Count == 2 ? 1 : 2;
        if (_shown.Count == 2)
        {
            var pair = new ChoiceRow();
            pair.Show(names, _shown.ToList().FindIndex(o => o.IsCurrent), [.. _shown.Select(o => o.Name)]);
            pair.Chosen += i => Use(_shown[i]);
            Children.Add(pair);
            return;
        }
        for (var i = 0; i < _shown.Count; i++)
        {
            var output = _shown[i];
            var name = new FineText { Text = names[i], FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var button = new Button
            {
                Content = name, Height = 32, MinHeight = 0, MinWidth = 0, Padding = new(8, 0), CornerRadius = new(BarPanel.ItemCorner), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            if (output.IsCurrent) button.Classes.Add("primary");
            AutomationProperties.SetName(button, output.Name);
            AutomationProperties.SetItemStatus(button, output.IsCurrent ? "Suena por aquí" : "");
            ToolTip.SetTip(button, output.Name);
            button.Click += (_, _) => Use(output);
            Children.Add(button);
        }
    }
}
