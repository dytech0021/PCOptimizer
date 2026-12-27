# Instala um monitor virtual com HDR na MÁQUINA DE TESTE (descartável) do GitHub.
# Não é para rodar no computador de ninguém.
param([string]$Vdd = '25.7.23', [string]$Nefcon = 'v1.14.0')
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'so roda na maquina de teste do GitHub' }
$arm = (Get-CimInstance Win32_Processor | Select-Object -First 1).Architecture -eq 12
$pasta = Join-Path $env:RUNNER_TEMP 'vdd'; New-Item -ItemType Directory $pasta -Force | Out-Null

gh release view $Vdd --repo VirtualDrivers/Virtual-Display-Driver --json assets --jq '.assets[].name'
$padrao = if ($arm) { '*ARM64*Driver*Only*.zip' } else { '*x86*Driver*Only*.zip' }
gh release download $Vdd --repo VirtualDrivers/Virtual-Display-Driver -p $padrao -D $pasta --clobber
gh release download $Nefcon --repo nefarius/nefcon -p '*.zip' -D $pasta --clobber
Get-ChildItem $pasta -Filter *.zip | ForEach-Object { Expand-Archive $_.FullName (Join-Path $pasta $_.BaseName) -Force }
Get-ChildItem $pasta -Recurse -File | ForEach-Object { $_.FullName.Substring($pasta.Length) }

$inf = Get-ChildItem $pasta -Recurse -Filter MttVDD.inf | Select-Object -First 1
$cat = Get-ChildItem $inf.DirectoryName -Filter *.cat | Select-Object -First 1
$cadeia = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2Collection
$cadeia.Import([IO.File]::ReadAllBytes($cat.FullName))
foreach ($c in $cadeia) {
  $f = Join-Path $pasta "$($c.Thumbprint).cer"
  [IO.File]::WriteAllBytes($f, $c.Export('Cert'))
  Import-Certificate -FilePath $f -CertStoreLocation Cert:\LocalMachine\TrustedPublisher | Out-Null
}
# Configuração padrão do driver, na pasta que ele lê.
New-Item -ItemType Directory C:\VirtualDisplayDriver -Force | Out-Null
$xml = Get-ChildItem $pasta -Recurse -Filter vdd_settings.xml | Select-Object -First 1
if ($xml) { Copy-Item $xml.FullName C:\VirtualDisplayDriver\ -Force }

$quem = if ($arm) { 'ARM64' } else { 'x64' }
$exe = Get-ChildItem $pasta -Recurse -Filter nefconw.exe | Where-Object { $_.DirectoryName -match "\\$quem$" } | Select-Object -First 1
$p = Start-Process $exe.FullName -ArgumentList 'install', "`"$($inf.FullName)`"", 'Root\MttVDD' -Wait -PassThru -WorkingDirectory $inf.DirectoryName
Write-Host "nefcon: codigo $($p.ExitCode)"
Start-Sleep 8
Get-PnpDevice -Class Display, Monitor -ErrorAction SilentlyContinue | Format-Table Status, Class, FriendlyName, InstanceId -AutoSize | Out-String -Width 200
Add-Type -AssemblyName System.Windows.Forms
[System.Windows.Forms.Screen]::AllScreens | ForEach-Object { Write-Host "tela $($_.DeviceName) $($_.Bounds) primaria=$($_.Primary)" }
