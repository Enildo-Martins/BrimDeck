using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// Portuguese (Brazil), keyed by the English text of each Loc.T pair (LocPt.Data.cs). A text built from an interpolated
// string is matched against its template, and the parts it was built from are put into the Portuguese template. What is
// translated is remembered; a text no table knows is shown in English.
internal static partial class LocPt
{
    private static readonly ConcurrentDictionary<string, string> Known = new(StringComparer.Ordinal);
    private static Regex?[]? _compiled;

    // Texts added in this fork.
    private static readonly Dictionary<string, string> Added = new(StringComparer.Ordinal)
    {
        ["Spring Equinox"] = "Equinócio de Primavera",
        ["Pure Brightness"] = "Luz Pura",
        ["Grain Rain"] = "Chuva dos Grãos",
        ["Start of Summer"] = "Início do Verão",
        ["Grain Buds"] = "Brotos de Grãos",
        ["Grain in Ear"] = "Grãos na Espiga",
        ["Summer Solstice"] = "Solstício de Verão",
        ["Minor Heat"] = "Calor Menor",
        ["Major Heat"] = "Calor Maior",
        ["Start of Autumn"] = "Início do Outono",
        ["End of Heat"] = "Fim do Calor",
        ["White Dew"] = "Orvalho Branco",
        ["Autumn Equinox"] = "Equinócio de Outono",
        ["Cold Dew"] = "Orvalho Frio",
        ["Frost's Descent"] = "Chegada da Geada",
        ["Start of Winter"] = "Início do Inverno",
        ["Minor Snow"] = "Neve Menor",
        ["Major Snow"] = "Neve Maior",
        ["Winter Solstice"] = "Solstício de Inverno",
        ["Minor Cold"] = "Frio Menor",
        ["Major Cold"] = "Frio Maior",
        ["Start of Spring"] = "Início da Primavera",
        ["Rain Water"] = "Água da Chuva",
        ["Awakening of Insects"] = "Despertar dos Insetos",
        ["Hide uninstalled apps"] = "Ocultar apps desinstalados",
        ["The icon of an app or game leaves the panel once it is uninstalled, and is back in its place if it is installed again."] = "O ícone de um app ou jogo sai do painel quando ele é desinstalado e volta ao mesmo lugar se for instalado de novo.",
        ["Add new Steam games"] = "Adicionar jogos novos da Steam",
        ["A game Steam has finished downloading appears at the end the next time the apps page opens. One you removed from the panel is not added again unless it is reinstalled."] = "Um jogo que a Steam terminou de baixar aparece no fim na próxima vez que a página de apps abrir. Um jogo que você removeu do painel não volta, a menos que seja reinstalado.",
        ["Not installed, hidden"] = "Não instalado, oculto",
        ["Steam game"] = "Jogo da Steam",
        ["Choose the apps and games for the apps page"] = "Escolha os apps e jogos que aparecem na página de apps",
        ["Open the panel for requests"] = "Abrir a ilha nos pedidos",
        ["The panel opens by itself for an approval or a question that can be answered on it, and closes once it is answered."]
            = "A ilha se abre sozinha quando o agente pede uma permissão ou faz uma pergunta que dá para responder nela, e se fecha depois da resposta.",
        ["Set each app's volume separately"] = "Ajustar o volume de cada app separadamente", ["Shortcuts"] = "Atalhos", ["Per app"] = "Por app",
        ["Move to the start"] = "Mover para o início", ["Move to the end"] = "Mover para o fim", ["System sounds"] = "Sons do sistema",
        ["No app has sound open"] = "Nenhum app está com som aberto", ["Add apps"] = "Adicionar apps", ["Search apps"] = "Pesquisar apps",
        ["Reading apps…"] = "Lendo os apps…", ["Choose a file…"] = "Escolher arquivo…", ["Put them first"] = "Colocar no início",
        ["No app matches"] = "Nenhum app encontrado", ["Click apps to choose them; several can be chosen"] = "Clique nos apps para escolher; dá para marcar vários",
        ["1 chosen"] = "1 escolhido", ["Choose from installed apps…"] = "Escolher entre os apps instalados…",
        ["Drag a tile to reorder"] = "Arraste um ícone para reordenar",
        ["Today "] = "Hoje ", ["Month "] = "Mês ", ["Energy today: "] = "Energia hoje: ", ["Billing cycle since "] = "Ciclo da conta desde ",
        ["Includes a fixed extra of "] = "Inclui um acréscimo fixo de ", ["Tariff "] = "Tarifa ",
        ["Set the tariff in Settings › Monitor to see it in reais"] = "Defina a tarifa em Configurações › Monitor para ver em reais",
        ["Energy cost"] = "Custo de energia", ["Keep reading the power"] = "Ler a potência sempre",
        ["Reads the power in the background so today and the billing cycle keep counting while the monitor is closed. Uses a little CPU."] = "Lê a potência em segundo plano para o dia e o ciclo da conta continuarem contando com o monitor fechado. Usa um pouco de CPU.",
        ["Tariff (R$/kWh)"] = "Tarifa (R$/kWh)",
        ["The price per kWh on your electricity bill, taxes included (total of the bill ÷ kWh used). Empty or 0 shows kWh."] = "O preço do kWh na sua conta de luz, com impostos (total da conta ÷ kWh consumidos). Vazio ou 0 mostra em kWh.",
        ["Fixed extra"] = "Acréscimo fixo",
        ["Watts the reading leaves out (monitor, drives, fans, speakers), added for the time the PC was read."] = "Watts que a leitura não pega (monitor, discos, ventoinhas, caixas de som), somados pelo tempo em que o PC foi lido.",
        ["Meter reading day"] = "Dia da leitura",
        ["The day of the month the meter is read; the month on the power line starts there."] = "O dia do mês em que o medidor é lido; o mês da linha de potência começa nele.",
    };

    public static string Translate(string english)
    {
        if (english.Length == 0) return english;
        if (Added.TryGetValue(english, out var added)) return added;
        if (english.EndsWith(" chosen", StringComparison.Ordinal) && int.TryParse(english[..^7], out var n)) return n + " escolhidos";
        if (Exact.TryGetValue(english, out var exact)) return exact;
        if (Known.TryGetValue(english, out var known)) return known;
        string result = english;
        var compiled = _compiled ??= new Regex?[Templates.Length];
        for (int i = 0; i < Templates.Length; i++)
        {
            var (prefix, pattern, template) = Templates[i];
            if (!english.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var regex = compiled[i] ??= new Regex(pattern, RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
            Match match;
            try { match = regex.Match(english); }
            catch (RegexMatchTimeoutException) { continue; }
            if (!match.Success) continue;
            result = Holes.Replace(template, hole => match.Groups["g" + hole.Groups[1].Value] is { Success: true } group ? Again(group.Value) : hole.Value);
            break;
        }
        if (Known.Count > 4096) Known.Clear();
        Known[english] = result;
        return result;
    }

    // A part put into a template may itself be a known text (a page's name, a state).
    private static string Again(string part) => Exact.TryGetValue(part, out var exact) ? exact : part;

    private static readonly Regex Holes = new(@"\{(\d+)\}", RegexOptions.CultureInvariant);

    // The data's labels (Loc.Label) once in English.
    public static readonly Dictionary<string, string> Labels = new(StringComparer.Ordinal)
    {
        ["5-hour limit"] = "Limite de 5 horas", ["Weekly limit"] = "Limite semanal", ["Monthly limit"] = "Limite mensal", ["Primary limit"] = "Limite principal",
        ["Secondary limit"] = "Limite secundário", ["Billing period limit"] = "Limite do período de cobrança", ["Plan limit"] = "Limite do plano",
        ["Daily busy-hour limit"] = "Limite diário no pico", ["Daily idle-hour limit"] = "Limite diário fora do pico", ["Outside models"] = "Modelos externos",
        ["Internal models"] = "Modelos internos", ["5-hour"] = "5 horas", ["Daily"] = "Diário", ["Weekly"] = "Semanal", ["Monthly"] = "Mensal",
        ["Primary"] = "Principal", ["Secondary"] = "Secundário", ["Billing period"] = "Período de cobrança", ["Plan"] = "Plano", ["Other"] = "Outros",
        ["Cursor models"] = "Modelos do Cursor", ["Other models"] = "Outros modelos", ["Tool calls"] = "Chamadas de ferramenta", ["Account balance"] = "Saldo da conta",
        ["Key balance"] = "Saldo da chave", ["Charged today"] = "Cobrado hoje", ["Charged this month"] = "Cobrado este mês", ["Budget left"] = "Orçamento restante",
        ["Key total"] = "Total da chave", ["Granted balance"] = "Saldo concedido", ["Topped-up balance"] = "Saldo recarregado", ["Frozen"] = "Congelado",
        ["Cash balance"] = "Saldo em dinheiro", ["Voucher balance"] = "Saldo em vouchers", ["Total cost"] = "Custo total", ["Extra usage"] = "Uso extra",
        ["Bonus quota"] = "Cota bônus", ["On-demand"] = "Sob demanda", ["Fast requests"] = "Requisições rápidas", ["Extra credits"] = "Créditos extras",
        ["Plan credits"] = "Créditos do plano", ["Add-on credits"] = "Créditos adicionais", ["All credits"] = "Todos os créditos", ["Daily credits"] = "Créditos diários",
        ["Monthly credits"] = "Créditos mensais", ["Personal"] = "Pessoal", ["Team"] = "Equipe", ["Enterprise"] = "Empresarial", ["calls"] = "chamadas",
        ["credits"] = "créditos", ["tokens"] = "tokens",
    };
    public static string Label(string english)
    {
        if (Labels.TryGetValue(english, out var label)) return label;
        if (english.EndsWith("-minute limit", StringComparison.Ordinal)) return "Limite de " + english[..^"-minute limit".Length] + " minutos";
        if (english.EndsWith("-hour limit", StringComparison.Ordinal)) return "Limite de " + english[..^"-hour limit".Length] + " horas";
        if (english.EndsWith("-minute", StringComparison.Ordinal)) return english[..^"-minute".Length] + " minutos";
        if (english.EndsWith("-hour", StringComparison.Ordinal)) return english[..^"-hour".Length] + " horas";
        if (english.EndsWith(" weekly", StringComparison.Ordinal)) return english[..^" weekly".Length] + " semanal";
        return Translate(english);
    }
}
