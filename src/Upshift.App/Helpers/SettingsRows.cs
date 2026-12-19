using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Upshift.App.Helpers;

/// <summary>
/// One settings row in the style of the Windows Community Toolkit's SettingsCard: the label and one line of help on the left,
/// the control on the right (or below it when Wide). Longer help goes in Tip, shown as an ⓘ with a tooltip. (The Toolkit's own
/// package isn't used: it pulls in the whole Windows App SDK metapackage, which this app leaves out on purpose.)
/// </summary>
[ContentProperty(Name = nameof(Action))]
public partial class SettingsCard : Grid
{
    private readonly TextBlock _header = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _description = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _tip = new() { Text = "ⓘ", FontSize = 12, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly StackPanel _texts = new() { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentPresenter _action = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    private bool _wide;

    public SettingsCard()
    {
        Padding = new Thickness(16, 12, 16, 12);
        MinHeight = 64;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        ColumnSpacing = 16;
        RowSpacing = 8;
        Background = Res("CardSurfaceBrush");
        BorderBrush = Res("HairlineBrush");
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _description.Foreground = Res("SubtleTextBrush");
        _tip.Foreground = Res("SubtleTextBrush");
        var line = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_tip, 1);
        line.Children.Add(_description);
        line.Children.Add(_tip);
        _texts.Children.Add(_header);
        _texts.Children.Add(line);
        Children.Add(_texts);
        Grid.SetColumn(_action, 1);
        Children.Add(_action);
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    public string Header
    {
        get => _header.Text;
        set { _header.Text = value; AutomationProperties.SetName(this, value); }
    }

    /// <summary>One line of help.</summary>
    public string Description
    {
        get => _description.Text;
        set { _description.Text = value; _description.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible; }
    }

    /// <summary>Longer help, in the ⓘ's tooltip.</summary>
    public string Tip
    {
        get => ToolTipService.GetToolTip(_tip) as string ?? "";
        set
        {
            _tip.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
            ToolTipService.SetToolTip(_tip, value);
            AutomationProperties.SetHelpText(this, value);
        }
    }

    /// <summary>Extra words the settings search finds this row by.</summary>
    public string Keywords { get; set; } = "";

    /// <summary>The control: a switch, a box, buttons…</summary>
    public object? Action
    {
        get => _action.Content;
        set => _action.Content = value;
    }

    /// <summary>The control goes under the text, full width (file rows, lists).</summary>
    public bool Wide
    {
        get => _wide;
        set
        {
            _wide = value;
            Grid.SetColumn(_action, value ? 0 : 1);
            Grid.SetRow(_action, value ? 1 : 0);
            Grid.SetColumnSpan(_action, value ? 2 : 1);
            _action.HorizontalAlignment = value ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
            _action.HorizontalContentAlignment = value ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        }
    }

    /// <summary>Briefly outlines the row (the settings search jumping to it).</summary>
    public void Flash()
    {
        BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        BorderThickness = new Thickness(2);
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1.6);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { BorderBrush = Res("HairlineBrush"); BorderThickness = new Thickness(1); };
        timer.Start();
    }
}

/// <summary>
/// A settings row that opens to more rows, in the style of the Toolkit's SettingsExpander: the header looks like a
/// SettingsCard (label, one line of help, an optional control on the right), the body holds the rows.
/// </summary>
[ContentProperty(Name = nameof(Body))]
public partial class SettingsExpander : Expander
{
    private readonly SettingsCard _head = new() { Background = null, BorderThickness = new Thickness(0), Padding = new Thickness(0, 8, 0, 8), MinHeight = 48 };

    public SettingsExpander()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        base.Header = _head;
    }

    public new string Header
    {
        get => _head.Header;
        set { _head.Header = value; AutomationProperties.SetName(this, value); }
    }

    public string Description { get => _head.Description; set => _head.Description = value; }
    public string Tip { get => _head.Tip; set => _head.Tip = value; }
    public string Keywords { get; set; } = "";
    /// <summary>A control in the header (a main switch).</summary>
    public object? HeaderAction { get => _head.Action; set => _head.Action = value; }

    public object? Body
    {
        get => Content;
        set => Content = value;
    }

    public void Flash() => _head.Flash();
}
