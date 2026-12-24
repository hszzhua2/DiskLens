#Requires -Version 7.2
param([string]$App=(Join-Path $PSScriptRoot '../out/DiskLens/app'),[string]$TempRoot=(Join-Path $PSScriptRoot '../out/tests'))
$ErrorActionPreference='Stop'
$base=(Resolve-Path "$PSScriptRoot/..").Path
$run=Join-Path $TempRoot ([guid]::NewGuid().ToString('N'))
$fixtures="$run/fixtures"
$test="$run/runtime/app"
New-Item -ItemType Directory -Path $test,"$fixtures/照片","$fixtures/存档" -Force|Out-Null
foreach($dir in 'engine','java','jre'){Copy-Item -LiteralPath "$App/$dir" -Destination $test -Recurse}
foreach($file in Get-ChildItem "$base/examples" -File -Recurse |Where-Object {$_.Directory.Name -ne '技术协议'}){
    Copy-Item -LiteralPath $file.FullName -Destination $fixtures
}
[IO.File]::WriteAllText("$fixtures/星桥验收.txt","这里仅有标题命中，正文没有提及。")
[IO.File]::WriteAllText("$fixtures/演示.txt","验收方案 可用性 99.9%")
$sample=[byte[]]::new(1048576)
[Random]::new(37).NextBytes($sample)
[IO.File]::WriteAllBytes("$fixtures/照片/样品.bin",$sample)
[IO.File]::WriteAllBytes("$fixtures/存档/旧附件.bin",$sample)
dotnet build "$base/src/DiskLens.csproj" -c Release -p:DefineConstants=SELFTEST -o $test
if($LASTEXITCODE){throw 'Self-test build failed'}
$process=Start-Process -FilePath "$test/DiskLens.exe" -WindowStyle Hidden -PassThru -Wait
$logs=Get-ChildItem $run -Recurse -File -Filter 'log.txt'
$logs|ForEach-Object {Get-Content -LiteralPath $_.FullName -Encoding utf8}
if($process.ExitCode -ne 0 -or !($logs|Select-String -SimpleMatch 'UI PASS')){throw "Tests failed. Inspect $run"}
Write-Output "Passed, private test results remain at $run"
