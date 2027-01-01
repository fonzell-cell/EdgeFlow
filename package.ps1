$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$files=@('release\0.3.0\EdgeFlow.exe','release\0.3.0\EdgeFlow-Android.apk','快速开始.txt','LICENSE','vendor\QRCoder-LICENSE.txt','vendor\ZXing-LICENSE.txt')
$archive=Join-Path $PWD 'release\0.3.0\EdgeFlow-0.3.0.zip'
Compress-Archive -LiteralPath $files -DestinationPath $archive -Force
$zip=[IO.Compression.ZipFile]::OpenRead($archive)
try{
    if($zip.Entries.Count -ne $files.Count){throw 'Unexpected package contents'}
    foreach($file in $files){
        $entry=$zip.GetEntry((Split-Path -Leaf $file))
        if(!$entry){throw "Missing entry $file"}
        $stream=$entry.Open()
        try{
            $hash=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
            if($hash -ne (Get-FileHash -LiteralPath $file).Hash){throw "Hash mismatch: $file"}
            Write-Output "PASS $file ($($entry.Length) bytes)"
        }finally{$stream.Dispose()}
    }
}finally{$zip.Dispose()}
Get-FileHash -LiteralPath @($files[0],$files[1],$archive) |ForEach-Object { $_.Hash+'  '+(Split-Path -Leaf $_.Path) } |Set-Content 'release\0.3.0\SHA256SUMS.txt' -Encoding ascii
