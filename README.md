<div align="center">

<img src="docs/icon.png" width="96" alt="Ícone do BrimDeck">

# BrimDeck · Ilha Dinâmica para Windows (edição pt-BR)

Uma "ilha dinâmica" no topo da tela do Windows 11: atalhos de apps e jogos, player de música, volume por aplicativo,
temperaturas e uso do PC, baterias dos dispositivos sem fio — tudo em português, escuro, translúcido e animado.

[![Baseado em](https://img.shields.io/badge/Fork%20de-MoFeng2223%2FBrimDeck%20v1.4.4-9CB9FF?style=flat-square)](https://github.com/MoFeng2223/BrimDeck)
[![Licença](https://img.shields.io/badge/Licen%C3%A7a-Apache%202.0-E5A385?style=flat-square)](LICENSE)
![Plataforma](https://img.shields.io/badge/Windows%2011-x64-0A84FF?style=flat-square)
![.NET](https://img.shields.io/badge/.NET%2010-WPF-B9A8FF?style=flat-square)
![Idioma](https://img.shields.io/badge/Interface-Portugu%C3%AAs%20(Brasil)-98DBB0?style=flat-square)

<a href="README.en.md">README original (English)</a> · <a href="README.zh-CN.md">简体中文</a>

<img src="docs/en-US/images/hero.png" width="100%" alt="A ilha abrindo a partir do topo da tela e alternando entre as páginas">

<sub>Imagem do projeto original; a interface desta edição está em português e tem a página extra de Apps.</sub>

</div>

---

## Sobre este projeto

Este repositório é um **fork** do [BrimDeck](https://github.com/MoFeng2223/BrimDeck), criado por
[MoFeng2223](https://github.com/MoFeng2223) e distribuído sob a licença **Apache 2.0**. Todo o núcleo do aplicativo — a ilha,
as animações, o player, o monitor do sistema, as baterias, os temas e o serviço de sensores — é trabalho do autor original.

Esta edição parte da versão **v1.4.4** e acrescenta o que faltava para ser o "painel do dia a dia" do meu PC:
interface completa em **português do Brasil**, uma página de **atalhos de apps e jogos** e **controle de volume geral e por app**.
As alterações foram feitas com a ajuda do [Claude Code](https://claude.com/claude-code).

## O que esta edição adiciona

### 🇧🇷 Interface em português (Brasil)
- Novo idioma **"Português (Brasil)"** em *Configurações › Idioma* (e escolhido automaticamente quando o Windows está em pt).
- ~1.900 textos traduzidos, mais ~250 modelos de frases com partes variáveis (números, nomes de apps, tempos).
- Os textos novos desta edição também têm tradução; um texto que nenhuma tabela conhece aparece em inglês, nunca quebrado.
- Ajuste no rodapé da página de uso para as legendas em português não serem cortadas.

### 🎮 Página de Apps (atalhos)
- Nova página com uma grade de ícones para abrir apps e jogos com um clique.
- **Adicionar fácil:** uma janela lista **todos os apps instalados** — inclusive apps da Microsoft Store, como o Teams — com
  busca, ícones e seleção de vários de uma vez. Também aceita `.exe`, `.lnk` e atalhos de jogos da Steam (`.url`).
- **Some sozinho:** o ícone de um app ou jogo desinstalado sai da página (e volta ao mesmo lugar se for reinstalado).
- **Jogos novos da Steam** entram na página sozinhos quando o download termina. As duas opções podem ser desligadas.
- Opção **"Colocar no início"** para os apps recém-adicionados irem para a frente da lista.
- **Reordenar arrastando:** segure e arraste um ícone; os outros deslizam com animação para abrir espaço.
- **Menu no botão direito:** abrir, abrir o local do arquivo, mover para o início/esquerda/direita/fim e remover.
  O menu usa o mesmo estilo da ilha, mantém a ilha aberta enquanto está na tela e fecha junto com ela.
- Na primeira vez, a página já vem com os atalhos encontrados no Menu Iniciar.

### 🔊 Volume geral e por aplicativo
- Barra de volume do sistema na página de Apps (arrastar, clicar ou rolar a roda do mouse; clique no ícone para mudo).
- Botão **"Por app"** abre um mixer com cada programa que está tocando som (jogo, navegador, Discord, Spotify…), cada um
  com seu ícone, sua barra de volume e mudo próprio — sem precisar abrir o mixer do Windows.

### 🌡️ Sensores mais rápidos
- A página de sensores passa a ficar "aquecida" enquanto a ilha está aberta em qualquer página, então abre na hora,
  sem o atraso de ~1 s que existia antes.
- Temperatura da CPU via o serviço de sensores avançados (ver [Sensores avançados](#sensores-avançados-temperatura-da-cpu)).

### ⚡ Custo de energia em reais
- A linha de potência do monitor mostra **"Hoje R$ x · Mês R$ y"**: quanto o PC gastou no dia e no ciclo da conta de luz.
- Em *Configurações › Monitor › Custo de energia*: tarifa em R$/kWh (vírgula ou ponto; vazio mostra em kWh), acréscimo
  fixo em W para o que a leitura não pega (monitor, discos…), dia da leitura do medidor (início do ciclo) e
  **"Ler a potência sempre"**, que continua contando em segundo plano com o monitor fechado.
- O tooltip da linha detalha kWh e R$ de hoje e do ciclo. O histórico fica em `%LOCALAPPDATA%\BrimDeck\energy.json`.
- É uma estimativa: a potência vem dos sensores (ou da soma CPU + GPU), não de um medidor na tomada.

## Arquivos alterados e adicionados

| Arquivo | O que faz |
|---|---|
| `src/BrimDeck.Core/LocPt.cs`, `LocPt.Data.cs` | Tradutor pt-BR (textos exatos + modelos com partes variáveis) |
| `src/BrimDeck.Core/Loc.cs` | Suporte ao terceiro idioma |
| `src/BrimDeck.Core/AppShortcut.cs`, `Settings.cs`, `DeckPages.cs` | Página de Apps: configurações, ordem e tamanho |
| `src/BrimDeck/AppsPanel.cs` | Grade de atalhos, arrastar para reordenar, menu, barra de volume e mixer por app |
| `src/BrimDeck/AppPresence.cs`, `src/BrimDeck.Core/SteamGames.cs` | O que ainda está instalado e os jogos da Steam |
| `src/BrimDeck/AppPickerWindow.cs` | Janela "Adicionar apps" com os apps instalados |
| `src/BrimDeck/SettingsApps.cs` | Configurações da página de Apps |
| `src/BrimDeck/MonitorPanel.cs` | Sensores sem atraso ao abrir |
| `src/BrimDeck/MainWindow*.cs`, `MainWindow.xaml`, `SettingsWindow.cs`, `UsagePanel.cs`, `DevicesPanel.cs` | Integração da nova página e ajustes de layout |
| `src/BrimDeck.Core/EnergyLedger.cs`, `src/BrimDeck/EnergyStore.cs`, `MonitorPower.cs`, `SettingsMonitor.cs` | Custo de energia: kWh por dia, ciclo da conta, R$ e configurações |
| `scripts/Instalar-Local.ps1` | Compila e instala a versão local com um comando |

## Como compilar e instalar

**Requisitos:** Windows 11 x64 e o [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/Enildo-Martins/BrimDeck.git
cd BrimDeck
.\scripts\Instalar-Local.ps1
```

O script compila o serviço de sensores e o aplicativo, fecha a versão aberta, copia tudo para a pasta `app\` (que não vai
para o Git) e abre a versão nova. Para iniciar com o Windows, ative a opção em *Configurações* da própria ilha.

Para fechar e abrir de novo a versão instalada: `.\scripts\Reiniciar.ps1`.

### Sensores avançados (temperatura da CPU)
A temperatura do processador precisa do driver [PawnIO](https://github.com/namazso/PawnIO.Setup) e do serviço
`BrimDeck.Sensors`:
1. Instale o PawnIO (passo 1 em *Configurações › Sensores avançados*).
2. Clique em **Ligar** no passo 2. O Windows pede permissão de administrador para registrar o serviço.

Numa compilação local, o `BrimDeck.Sensors.exe` precisa estar ao lado do `BrimDeck.exe` — o script já cuida disso.

## Créditos e licenças

Este projeto só existe graças ao trabalho destas pessoas e projetos open source:

| Projeto | Autor | Uso aqui | Licença |
|---|---|---|---|
| [BrimDeck](https://github.com/MoFeng2223/BrimDeck) | MoFeng2223 | Base completa do aplicativo (este repositório é um fork) | Apache 2.0 |
| [NAudio](https://github.com/naudio/NAudio) | Mark Heath e colaboradores | Volume do sistema e volume por aplicativo (WASAPI) | MIT |
| [PawnIO](https://github.com/namazso/PawnIO.Setup) | namazso | Driver usado pelo serviço de sensores para ler a CPU (instalado à parte, não incluído aqui) | Ver o projeto |
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) | ICSharpCode | Editor de texto do projeto original | MIT |
| [QRCoder](https://github.com/codebude/QRCoder) | Raffael Herrmann | QR codes do projeto original | MIT |
| [Jint](https://github.com/sebastienros/jint) | Sébastien Ros | Interpretador JavaScript do projeto original | BSD-2-Clause |
| [Bouncy Castle](https://github.com/bcgit/bc-csharp) | Legion of the Bouncy Castle | Criptografia do projeto original | MIT |
| [gRPC for .NET](https://github.com/grpc/grpc-dotnet), [Blake3.Managed](https://www.nuget.org/packages/Blake3.Managed), [ZstdSharp](https://github.com/oleg-st/ZstdSharp) | Vários | Dependências do projeto original | Apache 2.0 / MIT |
| [.NET](https://github.com/dotnet/runtime) / WPF | Microsoft | Plataforma | MIT |

As dependências do projeto original estão declaradas nos arquivos `.csproj` em `src/`.

### Licença
Distribuído sob a **Apache License 2.0**, a mesma do projeto original — veja [LICENSE](LICENSE).
Conforme a seção 4(b) da licença, os arquivos modificados nesta edição estão listados acima e no histórico de commits.
Esta edição **não é oficial** e não tem vínculo com o autor original; problemas desta versão devem ser relatados aqui,
não no repositório original.
