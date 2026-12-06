# Compila o BrimDeck (e o serviço de sensores) e instala a versão nova na pasta app\ deste projeto.
# Uso (na raiz do repositório):  .\scripts\Instalar-Local.ps1
# A pasta app\ não vai para o Git (.gitignore): é só a cópia que roda neste PC.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$app = Join-Path $repo 'app'
$bin = Join-Path $repo 'src\BrimDeck\bin\x64\Release\net10.0-windows10.0.19041.0'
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
Copy-Item "$sensors\BrimDeck.Sensors.exe" $bin -Force

Write-Host '3/4 Fechando o BrimDeck aberto...' -ForegroundColor Cyan
Get-Process BrimDeck -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 800

Write-Host '4/4 Copiando para app\ e abrindo...' -ForegroundColor Cyan
robocopy $bin $app /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy falhou (código $LASTEXITCODE)" }
Start-Process (Join-Path $app 'BrimDeck.exe')
Write-Host 'Pronto.' -ForegroundColor Green
