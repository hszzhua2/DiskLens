param([string] $Root = (Split-Path $PSScriptRoot),[string] $Jdk = 'C:\Program Files\Android\openjdk\jdk-21.0.8')
$ErrorActionPreference='Stop'
$src=Join-Path $Root 'df'
$dest=Join-Path $Root 'runtime/java'
New-Item -ItemType Directory -Path "$dest/lib","$dest/classes" -Force|Out-Null
Get-ChildItem "$src/lib" -File -Recurse -Filter '*.jar' | Where-Object Name -NotMatch '(-src|-sources)\.jar|swt-.*(gtk|cocoa)' | Copy-Item -Destination "$dest/lib" -Force
Copy-Item -Path "$src/dist/lang/*.properties" -Destination "$dest/classes"
New-Item -ItemType Directory -Force -Path "$dest/classes/org/apache/tika/mime" |Out-Null
Copy-Item "$src/src/org/apache/tika/mime/tika-mimetypes.xml" "$dest/classes/org/apache/tika/mime"
Copy-Item "$src/dist/epl-v10.html" "$dest/"
$fork="$Root/engine-src"
New-Item -ItemType Directory -Force -Path $fork |Out-Null
Copy-Item -Recurse -Path "$src/src/*" -Destination $fork -Force
$p="$fork/net/sourceforge/docfetcher/model/parse/ParseService.java"
$t=[IO.File]::ReadAllText($p)
$i=$t.IndexOf('Display.getDefault().asyncExec')
$j=$t.IndexOf('throw new ParseException(e);',$i)
if ($i -lt 0 -or $j -lt $i) {throw 'DocFetcher source revision mismatch'}
[IO.File]::WriteAllText($p,$t.Remove($i,$j-$i))
$p="$fork/net/sourceforge/docfetcher/model/parse/MSOffice2007Parser.java"
$t=[IO.File]::ReadAllText($p).Replace('setMinInflateRatio(0)','setMinInflateRatio(0.01)').Replace('0xFFFFFFFFL','67108864L')
[IO.File]::WriteAllText($p,$t)
$files=Get-ChildItem -Path $fork -File -Recurse -Filter '*.java' | ForEach-Object { '"'+$_.FullName.Replace('\','/')+'"' }
[IO.File]::WriteAllLines("$Root/sources.txt",$files,[Text.UTF8Encoding]::new($false))
& "$Jdk/bin/javac.exe" -encoding UTF-8 -proc:none -cp "$dest/lib/*" -d "$dest/classes" "@$Root/sources.txt"
if($LASTEXITCODE -ne 0){throw "javac failed"}
& "$Jdk/bin/jar.exe" --create --file "$dest/engine.jar" -C "$dest/classes" .
if($LASTEXITCODE -ne 0){throw "jar failed"}
