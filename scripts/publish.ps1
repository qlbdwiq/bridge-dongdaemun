$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
dotnet run --project tests -c Release
if ($LASTEXITCODE) { throw 'Core checks failed' }
dotnet publish StageControl -c Release -r win-x64 --self-contained true -o artifacts/StageControl-win-x64 -p:PublishSingleFile=false
if ($LASTEXITCODE) { throw 'Publish failed' }
Copy-Item README.md,docs/USER-GUIDE.ko.md,docs/TEST-RESULTS.md,docs/LIMITATIONS.md,THIRD-PARTY-NOTICES.md artifacts/StageControl-win-x64
Copy-Item THIRD-PARTY-QRCoder-LICENSE.txt artifacts/StageControl-win-x64/QRCoder-LICENSE.txt
Copy-Item third-party artifacts/StageControl-win-x64/third-party -Recurse -Force
Compress-Archive -Path artifacts/StageControl-win-x64/* -DestinationPath artifacts/StageControl-win-x64.zip -Force
Get-FileHash artifacts/StageControl-win-x64.zip -Algorithm SHA256
