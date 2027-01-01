param([string]$Jdk=$env:JAVA_HOME)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if(!$Jdk){throw 'Set JAVA_HOME to JDK 17 or pass -Jdk.'}
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
[void](New-Item -Type Directory -Force -Path obj\testclasses)
& "$Jdk\bin\javac.exe" -encoding UTF-8 -cp vendor\zxing-core-3.5.3.jar -d obj\testclasses android\src\cn\edgeflow\pointer\Link.java android\src\cn\edgeflow\pointer\TouchQueue.java android\src\cn\edgeflow\pointer\WindowPolicy.java tests\TestPhone.java tests\TestTouch.java
if($LASTEXITCODE){throw 'javac failed'}
& "$Jdk\bin\java.exe" -cp obj\testclasses cn.edgeflow.pointer.TestTouch
if($LASTEXITCODE){throw 'Touch tests failed'}
dotnet run --project tests -c Release -- "$Jdk\bin\java.exe"
if($LASTEXITCODE){throw 'Interop test failed'}
$exe=(Resolve-Path '.\release\0.3.0\EdgeFlow.exe').Path
$job=Start-Process -FilePath $exe -ArgumentList '--check' -WindowStyle Hidden -PassThru
if(!$job.WaitForExit(15000)){throw 'Windows check timeout'}
Get-Content (Join-Path (Split-Path $exe) 'checks.txt')
if($job.ExitCode){throw 'Windows check failed'}
