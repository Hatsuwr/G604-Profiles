param([string]$Target = 'G604 Profiles.exe',[switch]$Test)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
  $net = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
  $argsBuild=@('/nologo','/platform:x64','/optimize+','/langversion:5','/codepage:65001','/warnaserror+','/r:System.Xaml.dll','/r:System.Core.dll','/r:System.dll')
  foreach ($lib in 'WindowsBase','PresentationFramework','PresentationCore','UIAutomationTypes') { $argsBuild+="/r:$net\WPF\$lib.dll" }
  $argsBuild+=@('/resource:Main.xaml,Main.xaml','/resource:Theme.xaml,Theme.xaml',"/out:$Target")
  if(Test-Path -LiteralPath 'App.ico') { $argsBuild+=@('/win32icon:App.ico','/resource:App.ico,App.ico') }
  if($Test){$argsBuild+=@('/target:exe','/main:G604.Checks','Checks.cs')} else {$argsBuild+='/target:winexe'}
  $argsBuild+=@('/r:System.Xml.dll','/r:System.Xml.Linq.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll')
  $argsBuild+=@('Theme.cs','Transport.cs','Device.cs','DpiMonitor.cs','Profiles.cs','ProfileBackup.cs','ProfilePicker.cs','Sequences.cs','Binding.cs','App.cs',
     'FocusWatcher.cs','SwitchOptions.cs','AppRulesDialog.cs','SwitchEngine.cs','Session.cs','ProfileHost.cs')
  & "$net\csc.exe" @argsBuild
  if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
} finally { Pop-Location }
