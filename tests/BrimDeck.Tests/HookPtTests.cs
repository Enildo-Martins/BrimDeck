using System.Text.Json;
using BrimDeck.Protocol;

// O que os hooks escrevem no cartão do pedido: em português, sem JSON, e sem botões quando só a janela do Claude pode responder.
static class HookPtTests
{
    public static void Run(Action<string, bool> check)
    {
        AgentHookPlan Claude(string tool, string args, string evt = "PermissionRequest") => AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code",
            JsonDocument.Parse($$"""{"hook_event_name":"{{evt}}","session_id":"s","permission_mode":"default","tool_name":"{{tool}}","tool_input":{{args}}}""").RootElement, chinese: false);
        bool before = HookPt.On;
        HookPt.On = true;
        try
        {
            var command = Claude("Bash", """{"command":"npm test"}""").Ask!;
            check("Hook in Portuguese: title and buttons of a command's approval",
                command.Title == "Quer executar um comando" && command.Code == "npm test" && command.Wait == true
                && command.Actions!.Select(a => a.Label).SequenceEqual(["Permitir", "Negar", "Permitir e mudar para o modo automático (nesta sessão)"])
                && command.Actions![0] is { Key: "allow", Style: "primary" });
            check("Hook in Portuguese: phrases around a name, and unknown words kept",
                HookPt.Of("Handle in Codex") == "Resolver no Codex" && HookPt.Of("Always allow npm") == "Sempre permitir npm" && HookPt.Of("Something else") == "Something else");
            var connector = Claude("mcp__gmail__send_message", """{"to":["a@b.c","d@e.f"],"subject":"Oi","draft":true,"extra":null}""").Ask!;
            check("Hook: a connector's approval reads as words, not JSON",
                connector.Title == "Quer usar send message (gmail)" && connector.Code == "to: a@b.c, d@e.f\nsubject: Oi\ndraft: True");
            check("Hook: a connector known by an identifier shows the tool's name alone",
                AgentHook.ToolName("mcp__0271d1ab-5151-46a7-8e40-61ecc9beb092__reply") == "reply" && AgentHook.ToolName("Bash") == "Bash");
            var access = Claude("mcp__computer-use__request_access", """{"_approval":"Calculadora: até 24 horas","apps":["Calculadora"],"reason":"Teste"}""");
            var used = Claude("mcp__computer-use__request_access", """{"apps":["Calculadora"],"reason":"Teste"}""", "PostToolUse");
            check("Hook: what only the Claude window can answer is told without buttons, and its result closes it",
                access.Ask is null && access.Notice is { Title: "Quer controlar aplicativos deste PC", Body: "Responda na janela do Claude", Actions: null } told
                && told.Code!.StartsWith("Calculadora: até 24 horas\napps: Calculadora") && access.Report!.Call == used.Report!.Call);
        }
        finally { HookPt.On = before; }
    }
}
