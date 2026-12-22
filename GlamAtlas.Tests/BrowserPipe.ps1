$ErrorActionPreference="Stop"
$info=[Diagnostics.ProcessStartInfo]::new((Resolve-Path "$PSScriptRoot/../dist/GlamAtlas/Browser/GlamAtlas.Browser.exe").Path)
$info.UseShellExecute=$false
$info.RedirectStandardInput=$true
$info.RedirectStandardOutput=$true
$info.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
$info.StandardOutputEncoding=[Text.Encoding]::UTF8
$info.WindowStyle='Hidden'
$info.Environment["WEBVIEW2_USER_DATA_FOLDER"]=Join-Path ([IO.Path]::GetTempPath()) ("GlamAtlas-Check-"+[guid]::NewGuid())
$child=[Diagnostics.Process]::Start($info)
try {
    $child.StandardInput.WriteLine('{"Site":2}')
    $child.StandardInput.Flush()
    $response=$child.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(18)).GetAwaiter().GetResult()
    if ($response -notlike "*MIRAPRI*"){throw "Missing response: $response"}
    Write-Output "PASS $response"
    foreach($msg in '@front 10 10 1392 936','@move 50 20 1200 850','@clear','{"Site":2}') {
        $child.StandardInput.WriteLine($msg)
    }
    $child.StandardInput.Flush()
    $reply=$child.StandardOutput.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(18)).GetAwaiter().GetResult()
    if($reply -notlike "*MIRAPRI*"){throw "Browser no longer accepts commands"}
    Write-Output "PASS panel command protocol"
} finally {
    $child.StandardInput.Close()
    if (!$child.WaitForExit(7000)){throw "Pipe disconnect timed out"}
    $child.Dispose()
}
