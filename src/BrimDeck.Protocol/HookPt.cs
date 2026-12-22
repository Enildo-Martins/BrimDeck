using System.Globalization;

namespace BrimDeck.Protocol;

// As palavras dos hooks em português (fork pt-BR). O brim.exe roda separado do BrimDeck e não conhece o LocPt dele; aqui fica só o
// que o AgentHook escreve: títulos, botões e recados dos pedidos. O texto inglês é a chave; o que não está aqui segue em inglês.
public static class HookPt
{
    // Se os textos saem em português: pelo idioma do Windows, como o AgentHook decide pelo chinês.
    public static bool On { get; set; } = CultureInfo.CurrentUICulture.Name.StartsWith("pt", StringComparison.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> Exact = new(StringComparer.Ordinal)
    {
        ["Allow"] = "Permitir",
        ["Deny"] = "Negar",
        ["Always allow"] = "Sempre permitir",
        ["Always allow "] = "Sempre permitir ",
        ["Allow access to "] = "Permitir acesso a ",
        [" (this session)"] = " (nesta sessão)",
        [" (this project)"] = " (neste projeto)",
        [" (this project, shared)"] = " (neste projeto, compartilhado)",
        [" (all projects)"] = " (em todos os projetos)",
        ["auto"] = "automático",
        ["accept edits"] = "aceitar edições",
        ["plan"] = "plano",
        ["default"] = "padrão",
        ["Wants to run a command"] = "Quer executar um comando",
        ["Wants to change a file"] = "Quer alterar um arquivo",
        ["Wants to edit a file"] = "Quer editar um arquivo",
        ["Wants to read a file"] = "Quer ler um arquivo",
        ["Wants to open a web page"] = "Quer abrir uma página da web",
        ["Wants to control apps on this PC"] = "Quer controlar aplicativos deste PC",
        ["Needs your choice"] = "Precisa da sua escolha",
        ["Needs approval"] = "Precisa de aprovação",
        ["Waiting for approval"] = "Aguardando aprovação",
        ["Waiting for you"] = "Aguardando você",
        ["Done"] = "Concluído",
        ["Stopped with an error"] = "Parou com erro",
        ["An error occurred"] = "Ocorreu um erro",
        ["ACP session error"] = "Erro na sessão ACP",
        ["Pass hook"] = "Liberar no hook",
        ["The agent refused to continue."] = "O agente se recusou a continuar.",
        ["The user denied this in BrimDeck."] = "O usuário negou isso no BrimDeck.",
        ["Passing the hook lets Gemini CLI continue; its terminal may still confirm if required by policy. Deny blocks immediately."]
            = "Liberar no hook deixa o Gemini CLI continuar; o terminal ainda pode pedir confirmação, se a política exigir. Negar bloqueia na hora."
    };

    // Frases com um nome no meio: o que vem antes e depois dele, em inglês e em português.
    private static readonly (string Before, string After, string PtBefore, string PtAfter)[] Around =
    [
        ("Allow and switch to ", " mode", "Permitir e mudar para o modo ", ""),
        ("Always allow ", "", "Sempre permitir ", ""),
        ("Wants to use ", "", "Quer usar ", ""),
        ("Wants to call ", "", "Quer chamar ", ""),
        ("Answer it in the ", " window", "Responda na janela do ", ""),
        ("Answer it in ", "", "Responda no ", ""),
        ("Answer in ", "", "Responder no ", ""),
        ("Handle in ", "", "Resolver no ", "")
    ];

    public static string Of(string en)
    {
        if (Exact.TryGetValue(en, out var exact)) return exact;
        foreach (var (before, after, ptBefore, ptAfter) in Around)
            if (en.Length > before.Length + after.Length && en.StartsWith(before, StringComparison.Ordinal) && en.EndsWith(after, StringComparison.Ordinal))
                return ptBefore + en[before.Length..^after.Length] + ptAfter;
        return en;
    }
}
