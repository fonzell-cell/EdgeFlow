#Requires -Version 7.0
[CmdletBinding()]
param([string]$Sdk=$env:ANDROID_HOME,[string]$Jdk=$env:JAVA_HOME,[switch]$AndroidOnly,[switch]$WindowsOnly,[string]$BuildTools,[string]$AndroidJar)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
function RunTool([string]$File,[string[]]$Arguments){
    & $File @Arguments
    if($LASTEXITCODE -ne 0){throw "$File failed ($LASTEXITCODE)"}
}
if($WindowsOnly -and $AndroidOnly){throw 'Select one build target or omit both switches.'}
& "$PSScriptRoot\dependencies.ps1" -AndroidOnly:$AndroidOnly -WindowsOnly:$WindowsOnly
$dest=Join-Path $PWD 'release\0.3.0'
[void](New-Item -Type Directory -Force -Path $dest)
if(!$WindowsOnly){
    if(!$Jdk){throw 'Set JAVA_HOME to a JDK 17 installation or pass -Jdk.'}
    if(!$Sdk -and !($BuildTools -and $AndroidJar)){throw 'Set ANDROID_HOME or pass -Sdk.'}
    $bt=if($BuildTools){$BuildTools}else{"$Sdk\build-tools\35.0.0"}
    $platform=if($AndroidJar){$AndroidJar}else{"$Sdk\platforms\android-35\android.jar"}
    $jar=(Resolve-Path -LiteralPath $platform).Path
    $java="$Jdk\bin\java.exe"; $src='android'
    $zxing=(Resolve-Path 'vendor\zxing-core-3.5.3.jar').Path
    if((Get-FileHash $zxing).Hash -ne '8D8064C1636FDAEF7189DD9055C7D59950A8940A12F2293956446EC3C109FD82'){throw 'Unexpected ZXing package'}
    $out='obj\apk-'+[guid]::NewGuid().ToString('N').Substring(0,8)
    [void](New-Item -Type Directory -Force -Path "$out\generated","$out\classes","$out\dex")
    RunTool "$bt\aapt2.exe" @('compile','--dir',"$src\res",'-o',"$out\resources.zip")
    RunTool "$bt\aapt2.exe" @('link','-I',$jar,'--manifest',"$src\AndroidManifest.xml",'--java',"$out\generated",'-o',"$out\app-raw.apk","$out\resources.zip")
    $files=@(Get-ChildItem -Path "$src\src","$out\generated" -Recurse -Filter '*.java'|ForEach-Object FullName)
    RunTool "$Jdk\bin\javac.exe" (@('-J-Duser.language=en','-encoding','UTF-8','-source','8','-target','8','-bootclasspath',"$bt\core-lambda-stubs.jar;$jar",'-classpath',$zxing,'-d',"$out\classes")+$files)
    RunTool "$Jdk\bin\jar.exe" @('cf',"$out\app.jar",'-C',"$out\classes",'.')
    RunTool $java @('-cp',"$bt\lib\d8.jar",'com.android.tools.r8.D8','--release','--min-api','26','--lib',$jar,'--output',"$out\dex","$out\app.jar",$zxing)
    RunTool "$Jdk\bin\jar.exe" @('uf',"$out\app-raw.apk",'-C',"$out\dex",'classes.dex')
    RunTool "$bt\zipalign.exe" @('-f','4',"$out\app-raw.apk","$out\aligned.apk")
    $dir=Join-Path $env:USERPROFILE '.android\edgeflow'
    [void](New-Item -ItemType Directory -Force -Path $dir)
    $ks="$dir\local-signing.p12"
    $passfile="$dir\pass.dpapi"
    Add-Type -AssemblyName System.Security
    try{
        if(!(Test-Path -LiteralPath $passfile)){
            if(Test-Path -LiteralPath $ks){throw 'Existing signing key needs the original credentials'}
            $random=New-Object byte[] 32
            [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($random)
            [IO.File]::WriteAllBytes($passfile,[Security.Cryptography.ProtectedData]::Protect($random,$null,'CurrentUser'))
        }
        $env:EDGEFLOW_SIGN=[Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($passfile),$null,'CurrentUser'))
        if(!(Test-Path -LiteralPath $ks)){
            RunTool "$Jdk\bin\keytool.exe" @('-genkeypair','-storetype','PKCS12','-alias','edgeflow','-keyalg','RSA','-keysize','3072','-validity','9000','-keystore',$ks,'-storepass:env','EDGEFLOW_SIGN','-dname','CN=EdgeFlow Local Build')
        }
        $apk="$dest\EdgeFlow-Android.apk"
        RunTool $java @('-jar',"$bt\lib\apksigner.jar",'sign','--ks',$ks,'--ks-key-alias','edgeflow','--ks-pass','env:EDGEFLOW_SIGN','--v4-signing-enabled','false','--out',$apk,"$out\aligned.apk")
        RunTool $java @('-jar',"$bt\lib\apksigner.jar",'verify','--verbose',$apk)
        RunTool "$bt\zipalign.exe" @('-c','4','release\0.3.0\EdgeFlow-Android.apk')
    }finally{$env:EDGEFLOW_SIGN=$null}
}
if(!$AndroidOnly){
    RunTool 'dotnet' @('publish','desktop','-c','Release','--no-self-contained','-r','win-x64','-p:PublishSingleFile=true','-p:DebugType=None','-o',"$dest")
}
