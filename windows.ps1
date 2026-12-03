# Gozcu - Windows kurulum ve guncelleme. PowerShell'e ya da Komut Istemi'ne yapistir:
#   powershell -ExecutionPolicy Bypass -c "irm https://raw.githubusercontent.com/RelaxS1/gozcu-app/main/windows.ps1 | iex"
# Son surumu indirir, SHA-256'yi dogrular, yonetici izni istemeden kurar ve baslatir.
& {
  $ErrorActionPreference = 'Stop'
  $ProgressPreference = 'SilentlyContinue'
  [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
  $repo = 'RelaxS1/gozcu-app'
  Write-Host 'Gozcu: son surum araniyor...'
  $rel = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/latest" -UseBasicParsing `
    -Headers @{ 'User-Agent' = 'Gozcu-Kurulum'; 'Accept' = 'application/vnd.github+json' }
  $ver = ([string]$rel.tag_name).TrimStart('v')
  $asset = $rel.assets | Where-Object { $_.name -eq "Gozcu-Kurulum-$ver.exe" } | Select-Object -First 1
  if (-not $asset) { throw "Bu surumde ($ver) Windows paketi yok." }
  $expectedDigest = [string]$asset.digest
  if ($expectedDigest -notmatch '^sha256:[0-9a-fA-F]{64}$') {
    throw "Bu surumde ($ver) Windows paketi icin gecerli SHA-256 ozeti yok."
  }
  $dir = Join-Path $env:TEMP 'Gozcu-Kurulum'
  New-Item -ItemType Directory -Force -Path $dir | Out-Null
  $file = Join-Path $dir $asset.name
  Write-Host "Gozcu $ver indiriliyor..."
  Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $file -UseBasicParsing -Headers @{ 'User-Agent' = 'Gozcu-Kurulum' }
  $hash = (Get-FileHash -Algorithm SHA256 -Path $file).Hash.ToLowerInvariant()
  if ("sha256:$hash" -ne $expectedDigest.ToLowerInvariant()) {
    Remove-Item $file -Force
    throw 'Indirilen dosya bozuk (SHA-256 tutmadi); kurulmadi.'
  }
  Write-Host 'Kuruluyor...'
  # -Wait kullanilmaz: kurulumun yeniden actigi Gozcu'yu da bekler ve hic bitmez. Yalniz kurulumun kendisi beklenir.
  $p = Start-Process -FilePath $file -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CLOSEAPPLICATIONS', '/RELAUNCH=1' -PassThru
  $null = $p.Handle
  $p.WaitForExit()
  Remove-Item $file -Force -ErrorAction SilentlyContinue
  if ($p.ExitCode -ne 0) { throw "Kurulum basarisiz (kod $($p.ExitCode))." }
  Write-Host "Gozcu $ver kuruldu. Saatin yanindaki simgeden acilir; Windows oturumu acilinca kendiliginden baslar."
  Write-Host 'Yeni surum cikinca Gozcu kendisi haber verir.'
}
