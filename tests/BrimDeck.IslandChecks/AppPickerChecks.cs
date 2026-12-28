using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

// "app-picker [arquivo.png]": a janela "Adicionar apps" com os apps deste PC, desenhada sem abrir nada na tela, e o que está instalado (AppPresence).
internal static class AppPickerChecks
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static IEnumerable<T> Within<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Within<T>(child)) yield return deeper;
        }
    }

    public static int Run(string? file)
    {
        // A fila de mensagens do App não roda aqui (OnStartup partiria de verdade).
        var app = new App();
        app.InitializeComponent();
        Loc.Use(Loc.Portuguese);
        int failed = 0;
        void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name); if (!ok) failed++; }

        var type = typeof(App).Assembly.GetType("BrimDeck.AppPickerWindow")!;
        List<AppShortcut>? added = null; bool first = false, closed = false;
        var have = new[] { new AppShortcut { Name = "Chrome", Path = @"C:\nada.lnk" }, new AppShortcut { Name = "CS2", Path = "steam://rungameid/730" } };
        var window = (Window)type.GetConstructors(Any)[0].Invoke([have, (Action<List<AppShortcut>, bool>)((list, start) => { added = list; first = start; })]);
        window.Closed += (_, _) => closed = true;
        var apps = type.GetMethod("ReadInstalled", Any)!.Invoke(null, null)!;
        type.GetField("_apps", Any)!.SetValue(window, apps);
        type.GetField("_read", Any)!.SetValue(window, true);
        type.GetMethod("Fill", Any)!.Invoke(window, null);

        var frame = (FrameworkElement)window.Content;
        window.Content = null;
        var host = new Border { Child = frame, Resources = window.Resources, Background = new SolidColorBrush(Color.FromRgb(90, 120, 150)) };
        System.Windows.Documents.TextElement.SetFontFamily(host, window.FontFamily);
        void Lay() { host.Measure(new Size(window.Width, window.Height)); host.Arrange(new Rect(0, 0, window.Width, window.Height)); host.UpdateLayout(); }
        Lay();
        var rows = Within<ToggleButton>(host).Where(row => row.HorizontalContentAlignment == HorizontalAlignment.Stretch).ToList();
        Console.WriteLine($"{rows.Count} apps");
        var add = (Button)type.GetField("_add", Any)!.GetValue(window)!;
        Check("Picker: nothing chosen, nothing to add", !add.IsEnabled);
        foreach (var row in rows.Where(row => row.IsHitTestVisible).Take(3)) { row.IsChecked = true; row.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
        Check("Picker: the button counts what is chosen", add.IsEnabled && ((TextBlock)add.Content).Text == "Adicionar (3)");
        Check("Picker: a game that is on the page under another address cannot be chosen again",
            rows.Where(row => System.Windows.Automation.AutomationProperties.GetName(row).StartsWith("Counter-Strike 2", StringComparison.Ordinal)).All(row => !row.IsHitTestVisible));

        // Espera os ícones, que o leitor do Shell entrega em outra thread.
        var fill = type.GetMethod("FillIcons", Any)!;
        for (int i = 0; i < 40; i++) { Thread.Sleep(50); fill.Invoke(window, null); }
        Lay();
        if (file is not null)
        {
            var bitmap = new RenderTargetBitmap((int)(window.Width * 1.5), (int)(window.Height * 1.5), 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(host);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(file); encoder.Save(output);
        }

        // O X: o clique não pode chegar à barra do título, que arrasta a janela e engolia o soltar do botão.
        var close = Within<Button>(host).First(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Fechar");
        Check("Picker: the cross is a button of its own size", close.ActualWidth >= 30 && close.ActualHeight >= 30);
        var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent };
        close.RaiseEvent(press);
        Check("Picker: a press on the cross does not move the window", press.Handled);
        add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check("Picker: adding hands over the three apps, at the end", added?.Count == 3 && !first);
        type.GetField("_open", Any)!.SetValue(null, null);
        var other = (Window)type.GetConstructors(Any)[0].Invoke([have, (Action<List<AppShortcut>, bool>)((_, _) => { })]);
        other.Closed += (_, _) => closed = true;
        closed = false;
        var otherFrame = (FrameworkElement)other.Content;
        otherFrame.Measure(new Size(500, 600)); otherFrame.Arrange(new Rect(0, 0, 500, 600));
        Within<Button>(otherFrame).First(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Fechar").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        bool over; try { other.Show(); over = false; other.Hide(); } catch (InvalidOperationException) { over = true; }
        Check("Picker: the cross closes the window", over);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        AppShortcut Of(string path) => new() { Name = path, Path = path };
        string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        var look = AppPresence.Read([Of(explorer), Of(@"C:\nao-existe\jogo.exe"), Of(@"Q:\jogo.exe"), Of(@"\\servidor\jogo.exe"), Of("shell:AppsFolder\\MSEdge"), Of("shell:AppsFolder\\Nao.Existe_123!App"),
            Of("https://example.com"), Of("shell:AppsFolder\\steam://rungameid/1245620"), Of("shell:AppsFolder\\steam://rungameid/3764200")]).GetAwaiter().GetResult();
        Console.WriteLine($"{watch.ElapsedMilliseconds} ms; faltando: {string.Join(" ; ", look.Missing)}");
        Console.WriteLine("Steam: " + string.Join(" ; ", look.Games?.Select(game => $"{game.Id} {game.Name} {game.Installed} [{AppPresence.ShortcutTo(game).Icon}]") ?? []));
        Check("Presence: only what is surely gone is missing", look.Missing.Contains(@"C:\nao-existe\jogo.exe") && look.Missing.Contains("shell:AppsFolder\\Nao.Existe_123!App")
            && !look.Missing.Overlaps([explorer, @"Q:\jogo.exe", @"\\servidor\jogo.exe", "https://example.com"]));
        return failed;
    }
}
