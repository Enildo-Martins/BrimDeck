# Fecha o BrimDeck (e o serviço de sensores) e abre de novo a versão instalada em app\.
# Uso: atalho "Reiniciar BrimDeck" no Menu Iniciar, ou .\scripts\Reiniciar.ps1
$exe = Join-Path (Split-Path $PSScriptRoot) 'app\BrimDeck.exe'
if (-not (Test-Path $exe)) { Write-Host "BrimDeck não encontrado em $exe. Rode scripts\Instalar-Local.ps1 primeiro."; exit 1 }
Get-Process BrimDeck, BrimDeck.Sensors -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1
Start-Process $exe -WorkingDirectory (Split-Path $exe)
