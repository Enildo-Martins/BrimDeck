# Compila o BrimDeck (e o serviço de sensores) e instala a versão nova na pasta app\ deste projeto.
# Uso (na raiz do repositório):  .\scripts\Instalar-Local.ps1
# A pasta app\ não vai para o Git (.gitignore): é só a cópia que roda neste PC.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$app = Join-Path $repo 'app'
$binRoot = Join-Path $repo 'src\BrimDeck\bin\x64\Release'
$sensors = Join-Path $repo 'out\sensors'
$env:PATH = "C:\Program Files\dotnet;$env:PATH"

Write-Host '1/4 Compilando o serviço de sensores...' -ForegroundColor Cyan
dotnet publish "$repo\src\BrimDeck.Sensors\BrimDeck.Sensors.csproj" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true -o $sensors --nologo -v q
if ($LASTEXITCODE) { throw 'Falha ao compilar o BrimDeck.Sensors' }

Write-Host '2/4 Compilando o BrimDeck...' -ForegroundColor Cyan
dotnet build "$repo\src\BrimDeck\BrimDeck.csproj" -c Release -p:Platform=x64 --nologo -v q
if ($LASTEXITCODE) { throw 'Falha ao compilar o BrimDeck' }
# Uma compilação local (sem o hash de uma release) usa o serviço que estiver ao lado do BrimDeck.exe (Native/SensorSetup.cs).
# A pasta de saída tem o nome do framework (net10.0-windows10.0.<versão do SDK do Windows>), que muda entre versões: usa a mais nova.
$bin = Get-ChildItem $binRoot -Directory -Filter 'net*-windows*' | Where-Object { Test-Path (Join-Path $_.FullName 'BrimDeck.exe') } |
    Sort-Object { (Get-Item (Join-Path $_.FullName 'BrimDeck.exe')).LastWriteTime } -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $bin) { throw "BrimDeck.exe não encontrado em $binRoot" }
Copy-Item "$sensors\BrimDeck.Sensors.exe" $bin -Force

# brim.exe (linha de comando) leva as sessões e os pedidos de aprovação do Claude Code e de outros agentes até a ilha; o
# BrimDeck.Notify é o avisador que ele usa. Sem eles na pasta do app, a página de agentes não consegue ligar nenhuma ferramenta.
# O BrimDeck.Startup (serviço de "Alta prioridade") fica de fora: a tarefa agendada já abre o app na entrada do Windows.
foreach ($tool in 'BrimDeck.Notify', 'BrimDeck.Cli') {
    dotnet publish "$repo\src\$tool\$tool.csproj" -c Release -r win-x64 --self-contained false -o "$repo\out\$tool" --nologo -v q
    if ($LASTEXITCODE) { throw "Falha ao compilar o $tool" }
    Get-ChildItem "$repo\out\$tool" -File | Where-Object { -not (Test-Path (Join-Path $bin $_.Name)) -or $_.Name -match '^(brim|BrimDeck\.Notify)' } |
        Copy-Item -Destination $bin -Force
}
if (-not (Test-Path (Join-Path $bin 'brim.exe'))) { throw 'brim.exe não foi gerado' }

Write-Host '3/4 Fechando o BrimDeck aberto...' -ForegroundColor Cyan
Get-Process BrimDeck -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

Write-Host '4/4 Copiando para app\ e abrindo...' -ForegroundColor Cyan
robocopy $bin $app /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy falhou (código $LASTEXITCODE)" }
# Pela tarefa de início com o Windows, quando existe: assim o app abre como na entrada do Windows, com os dados reais do
# usuário, mesmo quando este script roda num terminal isolado (por exemplo, o de um agente de IA).
if (Get-ScheduledTask -TaskName 'BrimDeck - iniciar com o Windows' -ErrorAction SilentlyContinue) { Start-ScheduledTask -TaskName 'BrimDeck - iniciar com o Windows' }
else { Start-Process (Join-Path $app 'BrimDeck.exe') }
Write-Host 'Pronto.' -ForegroundColor Green
