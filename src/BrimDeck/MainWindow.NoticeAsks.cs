using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// O painel que se abre sozinho quando um agente pede uma permissão ou faz uma pergunta que dá para responder aqui
// (DeckSettings.AgentAskOpens), no pedido e com a lista recolhida, e que se fecha depois da resposta, dada aqui ou na ferramenta.
// Abre sem tomar o teclado: quem está digitando continua digitando. O que só a ferramenta responde segue como aviso.
public partial class MainWindow
{
    // O pedido para o qual o painel se abriu, enquanto está aberto; a lista fica recolhida para ele.
    private string? _askOpened;
    // Se o painel se fecha com a resposta: não mais depois que o usuário escolhe outra linha.
    private bool _askCloses;
    private DispatcherTimer? _askClose;

    // O pedido que ainda espera a resposta daqui.
    private static bool WaitsHere(NoticeCenter center, string id)
        => center.Hub.Find(id) is { Awaited: true } notice && center.Awaits(notice) && AgentKeys.Ask(notice.ReplaceKey) is not null;

    // Um pedido chegou (NoticeCenter.Present), com o que o silencia (pausa, foco do Windows) já decidido. Não depende do aviso
    // da ilha, que não aparece com um painel aberto ou se fechando.
    internal void OpenForAsk(Notice notice)
    {
        if (!Settings.AgentAskOpens || !ShowsNewNotices || !notice.Awaited || AgentKeys.Ask(notice.ReplaceKey) is null) return;
        string id = notice.Id;
        // Depois que a espera da ferramenta foi registrada (NoticeCenter registra depois de mostrar).
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            // Escondida pelo usuário ou por uma regra (tela cheia), continua escondida.
            if (_app.Exiting || _preview || HiddenByRules || !DeckPages.Shown(Settings, DeckPage.Notices) || !WaitsHere(_app.Notices, id)) return;
            PlannerTrace.Note($"ask arrives: open {_expanded}, active {IsActive}, asking {AskHolds}");
            // Quem digita no painel ou já responde a outro pedido termina antes; o próximo vem em seguida (SettleAsk).
            if (_expanded && (IsActive || AskHolds)) return;
            bool opened = !_expanded;
            _askClose?.Stop();
            _askOpened = id; _askCloses = opened;
            OpenNoticesPage(byKey: false, focus: id);
            if (!_expanded) ForgetAsk();
        });
    }

    // O pedido segura o painel aberto quando o ponteiro só passa por ele; um clique fora ainda o fecha.
    private bool AskHolds => _expanded && _askOpened is { } id && CurrentPage == DeckPage.Notices && WaitsHere(_app.Notices, id);

    // Os avisos mudaram: respondido o pedido, vem o próximo que espera; sem outro, o painel se fecha.
    private void SettleAsk()
    {
        if (_askOpened is not { } id || !_expanded || WaitsHere(_app.Notices, id) || _askClose is { IsEnabled: true }) return;
        if (CurrentPage != DeckPage.Notices) return;
        // O usuário já usava o painel: fica com ele, e se fecha como sempre se o ponteiro já saiu.
        if (!_askCloses) { ForgetAsk(); if (!_pointerInside) PointerChanged(false); return; }
        if (_app.Notices.Hub.Notices.FirstOrDefault(n => WaitsHere(_app.Notices, n.Id)) is { } next)
        {
            _askOpened = _noticeFocus = next.Id;
            return;
        }
        // Um instante para ver que a resposta foi aceita.
        if (_askClose is null)
        {
            _askClose = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(900) };
            _askClose.Tick += (_, _) =>
            {
                _askClose.Stop();
                if (_askOpened is null || !_askCloses || !_expanded || _expandPinned || CurrentPage != DeckPage.Notices) return;
                // Outro pedido chegou nesse meio-tempo: fica aberto nele.
                if (_app.Notices.Hub.Notices.Any(n => WaitsHere(_app.Notices, n.Id))) { SettleAsk(); RenderNotices(); return; }
                SetExpanded(false);
            };
        }
        _askClose.Start();
    }

    private void ForgetAsk() { _askOpened = null; _askCloses = false; _askClose?.Stop(); }
}
