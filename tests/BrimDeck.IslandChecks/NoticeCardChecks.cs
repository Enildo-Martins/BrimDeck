using System.Collections;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// "notice-card [arquivo.png]": o cartão do pedido de um agente (comando, conector e o que só a janela do Claude responde), desenhado
// fora da tela em português, em duas larguras. Falha se um botão da resposta sair da coluna.
internal static class NoticeCardChecks
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static void Set(object owner, string name, object? value)
        => (owner.GetType().GetField(name, Any) ?? owner.GetType().GetField($"<{name}>k__BackingField", Any))!.SetValue(owner, value);

    // Um objeto criado sem construtor começa com as coleções nulas.
    private static void Fill(object owner)
    {
        foreach (var field in owner.GetType().GetFields(Any | BindingFlags.DeclaredOnly))
            if (field.GetValue(owner) is null && typeof(IEnumerable).IsAssignableFrom(field.FieldType) && !field.FieldType.IsAbstract && field.FieldType.GetConstructor([]) is not null
                && !typeof(DependencyObject).IsAssignableFrom(field.FieldType))
                field.SetValue(owner, Activator.CreateInstance(field.FieldType));
    }

    public static int Run(string? file)
    {
        // A fila de mensagens nunca roda aqui: rodando, o App partiria de verdade (OnStartup).
        var app = new App();
        app.InitializeComponent();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/ShelfResources.xaml", UriKind.Relative) });
        Loc.Use(Loc.Portuguese);
        HookPt.On = true;
        var look = new PanelLook(null);
        look.Use(app.Settings, reload: true);
        var center = (NoticeCenter)RuntimeHelpers.GetUninitializedObject(typeof(NoticeCenter));
        Fill(center);
        Set(center, "_app", app);
        Set(center, "Icons", new NoticeIcons(Dispatcher.CurrentDispatcher, _ => Task.FromResult<byte[]?>(null), _ => false));
        Set(center, "Hub", new NoticeHub(_ => null!, _ => true));
        Set(app, "Notices", center);
        var deck = (MainWindow)RuntimeHelpers.GetUninitializedObject(typeof(MainWindow));
        // Só o construtor do elemento, para o cartão poder ligar eventos nele; o da janela leria as configurações do usuário.
        typeof(FrameworkElement).GetConstructor([])!.Invoke(deck, null);
        Fill(deck);
        Set(deck, "_app", app);
        Set(deck, "_ownLook", look);
        Set(deck, "NoticesContent", new Grid());

        (string Tool, string Args)[] asks =
        [
            ("Bash", """{"command":"npm install && npm test -- --run src/pages","description":"Instala as dependências e roda os testes"}"""),
            ("mcp__gmail__send_message", """{"to":["cliente@exemplo.com"],"subject":"Orçamento","draft":true}"""),
            ("mcp__computer-use__request_access", """{"_approval":"Calculadora: até 24 horas","apps":["Calculadora"],"reason":"Teste do pedido de permissão"}"""),
            ("AskUserQuestion", """{"questions":[{"header":"Envio","question":"Posso mesclar na main e enviar para o GitHub?","multiSelect":false,"options":[{"label":"Pode enviar","description":"Mescla e faz o push"},{"label":"Agora não"}]}]}""")
        ];
        int failures = 0;
        var sheet = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(PanelTheme.ToColor(look.Current["surface"])) };
        var now = DateTimeOffset.UtcNow;
        foreach (double width in new[] { 290d, 380d })
            foreach (var (tool, args) in asks)
            {
                var plan = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", JsonDocument.Parse(
                    $$"""{"hook_event_name":"PermissionRequest","session_id":"s","permission_mode":"default","tool_name":"{{tool}}","tool_input":{{args}}}""").RootElement, chinese: false);
                var message = plan.Ask ?? plan.Notice!;
                var notice = new Notice
                {
                    Title = message.Title!, Body = message.Body ?? "", Code = message.Code ?? "", AppName = "Claude Code", AppKey = "cli:Claude Code", ReplaceKey = message.ReplaceId,
                    Origin = NoticeOrigin.Cli, Awaited = plan.Ask is not null, Capabilities = NoticeCapabilities.Actions,
                    Actions = [.. (message.Actions ?? []).Select(a => new NoticeAction(a.Key, a.Label!, Primary: a.Style == "primary"))]
                };
                // Uma pergunta é lida como a ilha a recebe e espera a resposta.
                if (message.Questions is { Count: > 0 })
                {
                    var input = NoticeIntake.FromPipe(message);
                    notice.Questions = [.. input.Questions]; notice.Id = "pergunta" + width;
                    var waits = (IDictionary)typeof(NoticeCenter).GetField("_waits", Any)!.GetValue(center)!;
                    waits[notice.Id] = null;
                }
                var session = new AgentSession("claude", "Claude Code", "s", AgentState.Approval, "Downloads", "", "", now, now) { Title = "Permissão para acessar arquivos", HostApp = "claude-desktop", HostPid = 1 };
                var card = (FrameworkElement)typeof(MainWindow).GetMethod("FocusColumn", Any)!.Invoke(deck, [notice, center, now, false, session])!;
                var frame = new Border { Width = width + 40, Height = 290, Padding = new Thickness(20, 12, 0, 12), Child = card };
                sheet.Children.Add(frame);
                frame.Measure(new Size(width + 40, 290)); frame.Arrange(new Rect(0, 0, width + 40, 290)); frame.UpdateLayout();
                foreach (var button in Buttons(card))
                {
                    var box = button.TransformToAncestor(card).TransformBounds(new Rect(button.RenderSize));
                    if (box.Right <= card.ActualWidth + .5 && box.Bottom <= card.ActualHeight + .5) continue;
                    Console.WriteLine($"FAIL: {tool} at {width}: a button leaves the card ({box})"); failures++;
                }
                if (Buttons(card).Any() == false) { Console.WriteLine($"FAIL: {tool}: no buttons"); failures++; }
            }
        if (file is not null)
        {
            sheet.Measure(new Size(double.PositiveInfinity, 290)); sheet.Arrange(new Rect(sheet.DesiredSize)); sheet.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)sheet.ActualWidth, 290, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(sheet);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(file); encoder.Save(stream);
        }
        if (failures == 0) Console.WriteLine("PASS: an agent's request card keeps its buttons inside at both widths");
        return failures == 0 ? 0 : 1;
    }

    private static IEnumerable<Button> Buttons(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            // O que rola dentro do cartão pode passar do pé dele.
            if (child is ScrollViewer) continue;
            if (child is Button button) yield return button;
            else foreach (var inner in Buttons(child)) yield return inner;
        }
    }
}
