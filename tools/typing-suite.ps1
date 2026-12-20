# Big live-typing test: presses real keys in real programs and checks what Retypo made of them.
# Start Retypo with RETYPO_LIVE_INJECTED=1 first. Don't touch the keyboard or mouse while it runs.
#   .\tools\typing-suite.ps1 -Apps notepad,chrome -Hotkey
param([string[]]$Apps = @("notepad"), [switch]$Hotkey, [int]$LetterMs = 70, [int]$SpaceMs = 350, [string]$Only = "")
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Path "$PSScriptRoot\TypeTest.cs" -ReferencedAssemblies System.Windows.Forms

# name | layout before typing | Cyrillic words typed as | text (what the person means) | expected after auto switch ("=" same as text, "?" just report)
$cases = @(
    "ru-basic|en|ru|привет как дела что делаешь|=",
    "ru-long|en|ru|я вчера смотрел фильм и он мне очень понравился|=",
    "ru-mixed|en|ru|короче я вчера смотрел new episode и там такой plot twist|=",
    "ru-slang|en|ru|ну я хз че делать завтра пойдем гулять|=",
    "ru-caps|en|ru|Привет Саша как ты|=",
    "ru-punct|en|ru|привет, как дела? норм|=",
    "ru-yo|en|ru|у меня всё норм|=",
    "ru-digits|en|ru|давай в 5 часов у метро|=",
    "en-basic|ru|ru|hello how are you doing today|=",
    "en-long|ru|ru|i think this is a really good idea|=",
    "en-mixed|ru|ru|send me the link пожалуйста|=",
    "en-slang|ru|ru|lol ok gg wp bro|?",
    "uk-basic|en|uk|привіт як справи|=",
    "uk-thanks|en|uk|дякую за допомогу брате|=",
    "uk-long|en|uk|що ти робиш сьогодні ввечері|=",
    "uk-apos|en|uk|п'ять хвилин і я буду|=",
    "keep-ru|ru|ru|обычный текст без ошибок|=",
    "keep-en|en|ru|normal english text here|=",
    "keep-tech|en|ru|I love Kubernetes and pgvector|=",
    "keep-short|en|ru|ok wasd gg|=",
    "typo-ru|en|ru|превет кок дела што делаеш|?",
    "typo-ru2|en|ru|я сегодня нге успел поесть потомучто работал|?",
    "typo-en|ru|ru|helo how ar yu|?",
    "typo-uk|en|uk|привит як справы|?"
)

$results = New-Object System.Collections.Generic.List[object]
$savedClip = try { [System.Windows.Forms.Clipboard]::GetText() } catch { "" }

function Find-Window([int]$procId, [string]$titleLike, [int]$timeoutSec = 15) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if ($titleLike) { $w = [TT]::FindByTitle($titleLike.TrimEnd('*')); if ($w -ne [IntPtr]::Zero) { return $w } }
        $p = Get-Process | Where-Object { $_.MainWindowHandle -ne 0 -and ($procId -and $_.Id -eq $procId) } | Select-Object -First 1
        if ($p) { return $p.MainWindowHandle }
        Start-Sleep -Milliseconds 300
    }
    return [IntPtr]::Zero
}

function Run-Cases([string]$app, [IntPtr]$h, [object[]]$list, [scriptblock]$prepare) {
    foreach ($c in $list) {
        $f = $c.Split("|"); $name = $f[0]; $lay = $f[1]; $cyr = $f[2]; $text = $f[3]; $exp = $f[4]
        if ($Only -and $name -notlike $Only) { continue }
        if (-not [TT]::Focus($h)) { $results.Add([pscustomobject]@{App=$app;Case=$name;Ok="NOFOCUS";Got="";Want=$text}); continue }
        if ($prepare) { & $prepare }
        [TT]::ClearField()
        [TT]::SetLayout($h, $lay)
        $missing = [TT]::Type($text + " ", $cyr, $LetterMs, $SpaceMs)
        Start-Sleep -Milliseconds 400
        $got = ([TT]::ReadField()).TrimEnd()
        [TT]::End()
        $ok = if ($exp -eq "?") { "info" } elseif ($got -ceq $text) { "OK" } else { "FAIL" }
        $row = [pscustomobject]@{App=$app; Case=$name; Ok=$ok; Got=$got; Want=$text; Missing=$missing; LayoutAfter=[TT]::LayoutOf($h)}
        if ($Hotkey -and $name -like "typo-*") {
            [TT]::Press(0x11, 0x12, 0x46)   # Ctrl+Alt+F, nothing selected: whole field
            Start-Sleep -Seconds 7
            $row | Add-Member AI (([TT]::ReadField()).Trim())
            [TT]::End()
        }
        $results.Add($row)
        "{0,-8} {1,-11} {2,-5} {3}" -f $app, $name, $ok, $got
    }
}

$tmp = Join-Path $env:TEMP "retypo-suite"; New-Item -ItemType Directory -Force $tmp | Out-Null
$page = Join-Path $tmp "test.html"
[IO.File]::WriteAllText($page, '<!doctype html><meta charset="utf-8"><title>Retypo test page</title><body style="background:#222;color:#eee;font:16px sans-serif"><p>Retypo typing test. Nothing here is sent anywhere.</p><textarea id="t" autofocus style="width:90%;height:300px;font-size:16px"></textarea>', (New-Object Text.UTF8Encoding $false))
$pageCe = Join-Path $tmp "test-ce.html"   # a rich text box like the Claude app, Telegram Web, Discord
[IO.File]::WriteAllText($pageCe, '<!doctype html><meta charset="utf-8"><title>Retypo test page CE</title><body style="background:#222;color:#eee;font:16px sans-serif"><p>Retypo typing test. Nothing here is sent anywhere.</p><div id="t" contenteditable="true" style="width:90%;min-height:300px;border:1px solid #666;padding:8px"></div><script>document.getElementById("t").focus()</script>', (New-Object Text.UTF8Encoding $false))

foreach ($app in $Apps) {
    switch ($app) {
        "notepad" {
            $file = Join-Path $tmp "notepad.txt"; [IO.File]::WriteAllText($file, "")
            $p = Start-Process notepad.exe -ArgumentList "`"$file`"" -PassThru
            $h = Find-Window $p.Id $null
            Run-Cases $app $h $cases $null
            Stop-Process -Id $p.Id
        }
        { $_ -in "chrome", "edge", "chrome-ce" } {
            $exe = if ($app -eq "edge") { "msedge.exe" } else { "chrome.exe" }
            $url = if ($app -eq "chrome-ce") { $pageCe } else { $page }
            $title = if ($app -eq "chrome-ce") { "Retypo test page CE*" } else { "Retypo test page*" }
            Start-Process $exe -ArgumentList "--new-window", ([Uri]$url).AbsoluteUri
            $h = Find-Window 0 $title
            Run-Cases $app $h $cases { }
            [TT]::Focus($h) | Out-Null; [TT]::Press(0x11, 0x57) # Ctrl+W closes the test tab
        }
        { $_ -in "spotify", "discord", "figma", "telegram" } {
            $subset = $cases | Where-Object { $_.Split("|")[0] -in "ru-basic", "ru-slang", "ru-mixed", "en-basic", "en-mixed", "uk-basic", "keep-en", "keep-ru", "keep-tech" }
            $procName = @{ spotify = "Spotify"; discord = "Discord"; figma = "Figma"; telegram = "Telegram" }[$app]
            $h = Find-Window 0 $null 1
            $p = Get-Process $procName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
            if (-not $p) {
                if ($app -eq "spotify") { Start-Process "$env:APPDATA\Spotify\Spotify.exe" } else { Start-Process "shell:AppsFolder\$(@{ discord = 'com.squirrel.Discord.Discord'; figma = 'com.squirrel.Figma.Figma'; telegram = 'Telegram.TelegramDesktop' }[$app])" }
                Start-Sleep 12
                $p = Get-Process $procName -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
            }
            if (-not $p) { "$app`: no window"; continue }
            $h = $p.MainWindowHandle
            [TT]::Focus($h) | Out-Null
            switch ($app) {
                "spotify" { $prep = { [TT]::Press(0x11, 0x4C) } }                                   # Ctrl+L: search box
                "discord" { [TT]::Press(0x11, 0x4B); Start-Sleep 1; $prep = $null }                # Ctrl+K: quick switcher (only a search)
                "figma" {                                                                            # the file search box on the home screen
                    Add-Type -AssemblyName UIAutomationClient
                    $script:figmaSearch = [System.Windows.Automation.AutomationElement]::FromHandle($h).FindFirst([System.Windows.Automation.TreeScope]::Descendants,
                        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, "Search")))
                    $prep = { if ($script:figmaSearch) { $script:figmaSearch.SetFocus(); Start-Sleep -Milliseconds 300 } }
                }
                default { $prep = $null }
            }
            Run-Cases $app $h $subset $prep
            [TT]::ClearField()
            if ($app -eq "discord") { [TT]::Press(0x1B) }                                          # Esc closes the switcher
        }
        default { "unknown app $app" }
    }
}

try { if ($savedClip) { [System.Windows.Forms.Clipboard]::SetText($savedClip) } } catch { }
$out = Join-Path $tmp ("results-" + (Get-Date -Format "HHmmss") + ".json")
$results | ConvertTo-Json -Depth 3 | Out-File $out -Encoding utf8
"results: $out"
$results | Group-Object App | ForEach-Object { "{0}: {1} OK, {2} FAIL, {3} info" -f $_.Name, @($_.Group | Where-Object Ok -eq "OK").Count, @($_.Group | Where-Object Ok -eq "FAIL").Count, @($_.Group | Where-Object Ok -eq "info").Count }
