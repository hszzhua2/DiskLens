#Requires -Version 7.2
param(
 [string]$Jdk=$env:JAVA_HOME,
 [string]$Work=(Join-Path $PSScriptRoot '../out'),
 [string]$DocFetcherCache='',
 [string]$Cache=(Join-Path $PSScriptRoot '../.cache')
)
$ErrorActionPreference='Stop'
if(!$IsWindows -or !(Test-Path -LiteralPath "$Jdk/bin/javac.exe")){throw 'Provide -Jdk with a Windows x64 JDK 21 directory.'}
$base=(Resolve-Path "$PSScriptRoot/..").Path
$Work=[IO.Path]::GetFullPath($Work,$PWD)
if(Test-Path -LiteralPath $Work){throw 'Choose an unused -Work directory.'}
$app=Join-Path $Work 'DiskLens/app'
$licenses=Join-Path $app 'licenses'
New-Item -ItemType Directory -Path $Cache,$Work,$app,$licenses -Force|Out-Null
function Get-VerifiedArchive([string]$Url,[string]$Hash){
    $file=Join-Path $Cache ($Url.Split('/')[-1])
    if(!(Test-Path -LiteralPath $file)){
        curl.exe -fsSL --proto '=https' --retry 2 -o "$file.part" $Url
        if($LASTEXITCODE -ne 0){throw "Download error $Url"}
        Move-Item -LiteralPath "$file.part" -Destination $file
    }
    if((Get-FileHash -LiteralPath $file).Hash -ne $Hash){throw "Incorrect SHA256 $file"}
    $file
}
$wds=Get-VerifiedArchive 'https://github.com/windirstat/windirstat/releases/download/release/v2.9.3/WinDirStat.zip' 'c980fee14389eb3a160415b0a07361900f3630f232501884863fec40f369a4a4'
$jre=Get-VerifiedArchive 'https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.13.1%2B2/OpenJDK21U-jre_x64_windows_hotspot_21.0.13.1_2.zip' 'e15ee1e54a5a3b38027a09cedfa87bc3348d7dd3ce50866dd3d9671d7fffc6c1'
$rev='1a22d23a029d2368c821ea39c0ddbcf44f91c202'
$df=Join-Path $Work df
$upstream=if($DocFetcherCache){(Resolve-Path -LiteralPath $DocFetcherCache).Path}else{'https://git.code.sf.net/p/docfetcher/code'}
git init -q $df
if($LASTEXITCODE){throw 'git init failed'}
git -C $df -c protocol.file.allow=always fetch --no-tags --depth 1 $upstream $rev
if($LASTEXITCODE){throw 'Could not fetch the pinned DocFetcher revision.'}
git -C $df -c core.autocrlf=false checkout -q --detach FETCH_HEAD
if($LASTEXITCODE -or (git -C $df rev-parse HEAD) -ne $rev){throw 'Incorrect DocFetcher revision'}
& "$PSScriptRoot/BuildEngine.ps1" -Root $Work -Jdk $Jdk
$engine=Join-Path $Work 'runtime/java'
New-Item -ItemType Directory -Path "$app/engine","$app/java","$licenses/docfetcher" -Force|Out-Null
Copy-Item -LiteralPath "$engine/engine.jar","$engine/epl-v10.html","$engine/lib" -Destination "$app/java" -Recurse
& "$Jdk/bin/javac.exe" -encoding UTF-8 -proc:none --release 21 -cp "$app/java/engine.jar;$app/java/lib/*" -d "$app/java" "$base/src/DeskWorker.java"
if($LASTEXITCODE){throw 'Worker compilation failed'}
[IO.Compression.ZipFile]::ExtractToDirectory($jre,"$Work/temurin")
$runtime=Get-ChildItem -Path "$Work/temurin" -Directory|Select-Object -First 1
Copy-Item -LiteralPath $runtime.FullName -Destination "$app/jre" -Recurse
[IO.Compression.ZipFile]::ExtractToDirectory($wds,"$Work/wds")
Copy-Item -LiteralPath "$Work/wds/x64/WinDirStat.exe" -Destination "$app/engine/WinDirStat-portable.exe"
Copy-Item -LiteralPath "$base/src/WinDirStat-portable.ini" -Destination "$app/engine"
if((Get-FileHash -LiteralPath "$app/engine/WinDirStat-portable.exe").Hash -ne 'C6925752FE688AA72115723F23DBB95A7E1C55F094A7D7F30ACB5F509A38045B'){throw 'Wrong scanner'}
dotnet publish "$base/src/DiskLens.csproj" -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $app
if($LASTEXITCODE){throw 'dotnet publish failed'}
Copy-Item -LiteralPath "$base/examples" -Destination "$Work/DiskLens/示例资料" -Recurse
$sample="$Work/DiskLens/示例资料/技术协议"
(Get-Item -LiteralPath "$sample/技术协议 v1.9.md").LastWriteTime=[datetime]'2026-10-05T10:00:00'
(Get-Item -LiteralPath "$sample/技术协议_v1.10（定稿）.md").LastWriteTime=[datetime]'2026-10-12T10:00:00'
(Get-Item -LiteralPath "$sample/技术协议-副本.md").LastWriteTime=[datetime]'2026-10-14T10:00:00'
Copy-Item -LiteralPath "$base/LICENSE","$base/THIRD_PARTY.md" -Destination "$Work/DiskLens"
Copy-Item -LiteralPath "$base/docs/START.txt" -Destination "$Work/DiskLens/先读我.txt"
Copy-Item -LiteralPath "$base/docs/GPL-3.0.txt" -Destination "$licenses/WinDirStat-GPL-3.0.txt"
Copy-Item -LiteralPath "$df/lib/lucene/LICENSE.txt" -Destination "$licenses/Apache-2.0.txt"
Copy-Item -LiteralPath "$df/dist/epl-v10.html" -Destination "$licenses/docfetcher"
$dep="$Work/DocFetcher-source"
New-Item -ItemType Directory -Path $dep|Out-Null
Copy-Item -LiteralPath "$Work/engine-src" -Destination "$dep/src" -Recurse
Copy-Item -LiteralPath "$df/dist/lang","$df/dist/epl-v10.html","$base/THIRD_PARTY.md","$PSScriptRoot/BuildEngine.ps1" -Destination $dep -Recurse
foreach($entry in Get-ChildItem -LiteralPath "$df/lib" -Recurse -File){
    $rel=[IO.Path]::GetRelativePath("$df/lib",$entry.FullName)
    if($entry.Name -match '(-sources|-src)\.jar$|_src\.zip$|-src.*\.zip$'){
        $where="$dep/lib/$rel"
    }elseif($entry.Name -match '(?i)licen[cs]e|copying|lgpl|cpl-|epl-|about\.htm' -or $rel -like '*about_files*'){
        $where="$licenses/docfetcher/$rel"
    }else{continue}
    New-Item -ItemType Directory -Path (Split-Path $where) -Force|Out-Null
    Copy-Item -LiteralPath $entry.FullName -Destination $where
}
Copy-Item -LiteralPath "$licenses/docfetcher" -Destination "$dep/licenses" -Recurse
$packages=(dotnet nuget locals global-packages --list).Split(': ',2)[1].Trim()
foreach($package in 'microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64'){
    $version=([IO.File]::ReadAllText("$app/DiskLens.deps.json")|ConvertFrom-Json -AsHashtable).libraries.Keys|Where-Object {$_ -like "*$package/*"}|Select-Object -First 1
    if(!$version){throw "Missing $package"}
    $folder=Join-Path $packages ($package+'/'+$version.Split('/')[-1])
    foreach($file in Get-ChildItem -LiteralPath $folder -File|Where-Object Name -match '^(LICENSE|THIRD-PARTY-NOTICES)'){
        Copy-Item -LiteralPath $file.FullName -Destination "$licenses/$package-$($file.Name)"
    }
}
if(!(Test-Path -LiteralPath "$app/jre/bin/java.exe")){throw 'Missing JRE'}
Write-Output "Run $app/DiskLens.exe"
