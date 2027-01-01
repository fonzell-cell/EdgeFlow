#Requires -Version 7.0
param([switch]$AndroidOnly,[switch]$WindowsOnly)
$ErrorActionPreference='Stop'
$vendor=Join-Path $PSScriptRoot 'vendor'
function Get-VerifiedFile([string]$Name,[string]$Url,[string]$Expected) {
    $path=Join-Path $vendor $Name
    if(!(Test-Path -LiteralPath $path)){
        Write-Host "Fetching $Name"
        $temp=Join-Path $vendor ([guid]::NewGuid().ToString('N')+'.part')
        Invoke-WebRequest -Uri $Url -OutFile $temp
        if((Get-FileHash -LiteralPath $temp).Hash -ne $Expected){throw "Checksum mismatch: $Name"}
        Move-Item -LiteralPath $temp -Destination $path
    }
    if((Get-FileHash -LiteralPath $path).Hash -ne $Expected){throw "Checksum mismatch: $Name"}
}
if(!$WindowsOnly){
    Get-VerifiedFile 'zxing-core-3.5.3.jar' 'https://repo.maven.apache.org/maven2/com/google/zxing/core/3.5.3/core-3.5.3.jar' '8D8064C1636FDAEF7189DD9055C7D59950A8940A12F2293956446EC3C109FD82'
}
if(!$AndroidOnly){
    Get-VerifiedFile 'QRCoder.1.6.0.nupkg' 'https://api.nuget.org/v3-flatcontainer/qrcoder/1.6.0/qrcoder.1.6.0.nupkg' 'D84BFFE9DECF1FA2B8755610407959F998209029C3B6B95A1B282CEB9983A36F'
    $dll=Join-Path $vendor 'QRCoder.dll'
    if(!(Test-Path -LiteralPath $dll)){
        $zip=[IO.Compression.ZipFile]::OpenRead((Join-Path $vendor 'QRCoder.1.6.0.nupkg'))
        try{
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('lib/net6.0/QRCoder.dll'),$dll)
        }finally{$zip.Dispose()}
    }
    if((Get-FileHash -LiteralPath $dll).Hash -ne '3C5674F67A97FD9ED38DD537D892EE9EFD328AFAD4D6C1D67F99FDE2C108DD57'){throw 'Unexpected QRCoder library'}
}
