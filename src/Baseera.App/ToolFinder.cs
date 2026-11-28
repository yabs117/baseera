using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Baseera.App.Services;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;
using ScrollBar = System.Windows.Controls.Primitives.ScrollBar;

namespace Baseera.App;

internal sealed record ToolChoice(string Id, string Title, string Detail, string Scope);

internal sealed class ToolFinder : Window
{
    private const string AllCommands = "workspaceFinderCommands";
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;
    private readonly ToolChoice[] choices;
    private readonly CultureInfo culture = CultureInfo.GetCultureInfo(Settings.Current.Language);
    private readonly TextBox input = new() { MaxLength = 128 };
    private readonly ListBox results = new();
    private readonly TextBlock scopeLabel = new(), empty = new();
    private readonly Button clear;
    private string selectedScope = AllCommands;

    public string? Destination { get; private set; }

    internal ToolFinder(MainWindow owner, ToolChoice[] choices)
    {
        this.choices = choices;
        Owner = owner;
        Title = I18n.T("workspaceFinder");
        Width = Math.Clamp(Math.Min(owner.ActualWidth, SystemParameters.WorkArea.Width) - 36, 300, 600);
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        FontFamily = Brand.InterfaceFont;
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(culture.Name);
        FontSize = 13;
        Icon = Brand.WindowIcon;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        clear = ToolbarButton("ToolFinderClear", "workspaceFinderClear", Icons.Create("close", 12, "Muted"), 2);
        clear.Click += (_, _) => { input.Clear(); input.Focus(); };

        var content = new StackPanel { FlowDirection = culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
        KeyboardNavigation.SetTabNavigation(content, KeyboardNavigationMode.Cycle);
        content.Children.Add(BuildSearchBar());
        ConfigureResults();
        content.Children.Add(results);

        empty.Text = I18n.T("workspaceFinderEmpty");
        empty.FontSize = 12;
        empty.TextAlignment = TextAlignment.Center;
        empty.TextWrapping = TextWrapping.Wrap;
        empty.Padding = new Thickness(12, 11, 12, 12);
        empty.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetAutomationId(empty, "ToolFinderEmpty");
        AutomationProperties.SetLiveSetting(empty, AutomationLiveSetting.Polite);
        content.Children.Add(empty);

        var surface = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(8),
            Child = content
        };
        surface.SetResourceReference(Border.BackgroundProperty, "Surface");
        surface.SetResourceReference(Border.BorderBrushProperty, "Line");
        AutomationProperties.SetAutomationId(surface, "ToolFinderSurface");

        var frame = new Grid();
        var shadow = new Border
        {
            CornerRadius = surface.CornerRadius,
            Margin = surface.Margin,
            Background = Brushes.Black,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { BlurRadius = 11, ShadowDepth = 1, Opacity = 0.35 }
        };
        frame.Children.Add(shadow);
        frame.Children.Add(surface);
        Content = frame;

        input.TextChanged += (_, _) => UpdateResults();
        results.MouseLeftButtonUp += (_, args) =>
        {
            if (args.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(results, source) is ListBoxItem { IsSelected: true })
                OpenSelected();
        };
        PreviewKeyDown += HandleKeys;
        Loaded += (_, _) => input.Focus();
        UpdateResults();
    }

    private Border BuildSearchBar()
    {
        input.Tag = I18n.T("workspaceFinderHint");
        input.Padding = new Thickness(6, 4, 2, 2);
        input.Margin = new Thickness(0);
        input.Height = 29;
        input.BorderThickness = new Thickness(0);
        input.Background = Brushes.Transparent;
        input.FontSize = 14;
        input.VerticalAlignment = VerticalAlignment.Center;
        input.TabIndex = 1;
        AutomationProperties.SetName(input, Title);
        AutomationProperties.SetHelpText(input, I18n.T("workspaceFinderHint"));
        AutomationProperties.SetAutomationId(input, "ToolFinderQuery");

        var shortcut = new TextBlock { Text = "Esc", FontSize = 11, FlowDirection = FlowDirection.LeftToRight };
        shortcut.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var close = ToolbarButton("ToolFinderClose", "close", shortcut, 3);
        AutomationProperties.SetAcceleratorKey(close, "Esc");
        close.Click += (_, _) => Close();

        var row = new DockPanel { Margin = new Thickness(4, 3, 4, 3) };
        var scope = BuildScopeButton();
        DockPanel.SetDock(scope, Dock.Left);
        row.Children.Add(scope);
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        DockPanel.SetDock(clear, Dock.Right);
        row.Children.Add(clear);
        row.Children.Add(input);

        var bar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = row };
        bar.SetResourceReference(Border.BorderBrushProperty, "Line");
        return bar;
    }

    private Button BuildScopeButton()
    {
        scopeLabel.Text = I18n.T(selectedScope);
        scopeLabel.FontWeight = FontWeights.SemiBold;
        scopeLabel.VerticalAlignment = VerticalAlignment.Center;
        var caption = new StackPanel { Orientation = Orientation.Horizontal };
        caption.Children.Add(scopeLabel);
        var arrow = Icons.Create("chevronDown", 11, "Muted");
        arrow.Margin = new Thickness(5, 0, 0, 0);
        caption.Children.Add(arrow);

        var button = ToolbarButton("ToolFinderScope", AllCommands, caption, 0);
        button.Padding = new Thickness(10, 1, 8, 1);
        button.SetResourceReference(BackgroundProperty, "Selected");
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("AssistantPopup"),
            PlacementTarget = button,
            Placement = PlacementMode.Bottom,
            VerticalOffset = 5,
            MinWidth = 165,
            FlowDirection = culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            FontFamily = FontFamily,
            Language = Language,
            FontSize = 13
        };
        button.ContextMenu = menu;
        AutomationProperties.SetName(menu, I18n.T(AllCommands));
        foreach (string key in new[] { AllCommands, "yourTools", "workspaceFinderDiagnostics" })
        {
            var option = new MenuItem
            {
                Style = (Style)FindResource("AssistantPopupItem"),
                Header = I18n.T(key),
                IsCheckable = true,
                IsChecked = key == selectedScope
            };
            AutomationProperties.SetAutomationId(option, "ToolFinderScope-" + key);
            option.Click += (_, _) =>
            {
                selectedScope = key;
                scopeLabel.Text = I18n.T(key);
                AutomationProperties.SetName(button, scopeLabel.Text);
                button.ToolTip = scopeLabel.Text;
                foreach (MenuItem item in menu.Items)
                    item.IsChecked = ReferenceEquals(item, option);
                UpdateResults();
                Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => input.Focus()));
            };
            menu.Items.Add(option);
        }
        button.Click += (_, _) => menu.IsOpen = true;
        return button;
    }

    private Button ToolbarButton(string id, string label, FrameworkElement content, int tabIndex)
    {
        var button = new Button
        {
            Style = (Style)FindResource("ToolFinderToolbarButton"),
            Content = content,
            TabIndex = tabIndex,
            ToolTip = I18n.T(label)
        };
        AutomationProperties.SetAutomationId(button, id);
        AutomationProperties.SetName(button, I18n.T(label));
        return button;
    }

    private void ConfigureResults()
    {
        results.MaxHeight = 232;
        results.Padding = new Thickness(4);
        results.Background = Brushes.Transparent;
        results.BorderThickness = new Thickness(0);
        results.TabIndex = 4;
        results.ItemContainerStyle = (Style)FindResource("ToolFinderItem");
        var scrollbarStyle = new Style(typeof(ScrollBar), (Style)FindResource(typeof(ScrollBar)));
        scrollbarStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
        results.Resources[typeof(ScrollBar)] = scrollbarStyle;
        ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(results, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(results, I18n.T("workspaceFinderMatches"));
        AutomationProperties.SetAutomationId(results, "ToolFinderResults");
    }

    private void HandleKeys(object sender, System.Windows.Input.KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            args.Handled = true;
            Close();
        }
        else if (args.Key == Key.Enter && (input.IsKeyboardFocusWithin || results.IsKeyboardFocusWithin || ReferenceEquals(args.OriginalSource, input)))
        {
            args.Handled = true;
            OpenSelected();
        }
        else if (input.IsKeyboardFocusWithin && args.Key is Key.Up or Key.Down)
        {
            args.Handled = true;
            int next = results.SelectedIndex + (args.Key == Key.Up ? -1 : 1);
            if (next >= 0 && next < results.Items.Count)
            {
                results.SelectedIndex = next;
                results.ScrollIntoView(results.SelectedItem);
            }
        }
    }

    private ListBoxItem CreateResult(ToolChoice item)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        var icon = Icons.Create(item.Id, 16, "AccentInk");
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        row.Children.Add(icon);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        labels.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (item.Detail.Length > 0)
        {
            var detail = new TextBlock { Text = item.Detail, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            labels.Children.Add(detail);
        }
        Grid.SetColumn(labels, 1);
        row.Children.Add(labels);
        var arrow = Icons.Create(culture.TextInfo.IsRightToLeft ? "chevronLeft" : "chevronRight", 12, "Muted");
        Grid.SetColumn(arrow, 2);
        row.Children.Add(arrow);
        var entry = new ListBoxItem { Content = row, Tag = item.Id, ToolTip = item.Detail.Length > 0 ? item.Detail : item.Title };
        AutomationProperties.SetName(entry, item.Title);
        AutomationProperties.SetHelpText(entry, item.Detail);
        return entry;
    }

    private void UpdateResults()
    {
        string query = input.Text.Trim();
        var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var comparer = culture.CompareInfo;
        var matches = choices.Where(item => (selectedScope == AllCommands || item.Scope == selectedScope) &&
            terms.All(term => comparer.IndexOf(item.Title + " " + item.Detail + " " + item.Id, term, SearchOptions) >= 0));
        if (terms.Length > 0)
            matches = matches.OrderBy(item => comparer.Compare(item.Title, query, SearchOptions) == 0 || comparer.Compare(item.Id, query, SearchOptions) == 0 ? 0 :
                comparer.IsPrefix(item.Title, query, SearchOptions) ? 1 : 2);
        results.Items.Clear();
        foreach (var item in matches) results.Items.Add(CreateResult(item));
        bool hasResults = results.Items.Count > 0;
        results.SelectedIndex = hasResults ? 0 : -1;
        if (results.SelectedItem is { } first) results.ScrollIntoView(first);

        clear.Visibility = input.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        results.Visibility = hasResults ? Visibility.Visible : Visibility.Collapsed;
        bool announceEmpty = !hasResults && empty.Visibility != Visibility.Visible;
        empty.Visibility = hasResults ? Visibility.Collapsed : Visibility.Visible;
        if (announceEmpty && IsLoaded)
            UIElementAutomationPeer.CreatePeerForElement(empty)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OpenSelected()
    {
        if (results.SelectedItem is not ListBoxItem { Tag: string id }) return;
        Destination = id;
        DialogResult = true;
    }
}
