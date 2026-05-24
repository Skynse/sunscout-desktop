using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using SunScout.Desktop.Views.Dialogs;

namespace SunScout.Desktop.Views.Dialogs;

public partial class CreateProjectDialog : Window
{
    public CreateProjectDialog()
    {
        InitializeComponent();
        SourceCombo.SelectedIndex = 0;
        NameBox.Focus();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        NameBox.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && (e.KeyModifiers & KeyModifiers.Shift) == 0 && !DescriptionBox.IsFocused)
        {
            Submit();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnCreateClick(object? sender, RoutedEventArgs e) => Submit();

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void Submit()
    {
        var name = NameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            ErrorText.Text = "Project name is required.";
            NameBox.Focus();
            return;
        }

        ErrorText.Text = string.Empty;
        Close(new CreateProjectResult
        {
            Name = name,
            Description = DescriptionBox.Text?.Trim() ?? string.Empty,
            SourceType = (SourceCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "mixed",
        });
    }
}
