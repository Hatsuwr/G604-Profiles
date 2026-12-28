$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $fx=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
    if (!(Test-Path -LiteralPath 'tests')) { New-Item -ItemType Directory -Path 'tests' | Out-Null }
    & "$fx\csc.exe" /nologo /langversion:5 /platform:x64 /optimize+ /out:tests\Mock.exe /lib:"$fx\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,UIAutomationTypes.dll MockTest.cs Device.cs Profiles.cs ProfileBackup.cs Sequences.cs Theme.cs
    if($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    & .\tests\Mock.exe .\fixture.bin
    if($LASTEXITCODE -ne 0) { throw 'Tests failed' }
} finally { Pop-Location }
