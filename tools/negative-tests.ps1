# Places where Retypo must NOT change anything: a password field and a game-like window with no text field.
# Start Retypo with RETYPO_LIVE_INJECTED=1 first. Don't touch the keyboard or mouse while it runs.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Path "$PSScriptRoot\TypeTest.cs" -ReferencedAssemblies System.Windows.Forms
$tmp = Join-Path $env:TEMP "retypo-suite"; New-Item -ItemType Directory -Force $tmp | Out-Null

# 1. Password field in a browser
$page = Join-Path $tmp "password.html"
[IO.File]::WriteAllText($page, '<!doctype html><meta charset="utf-8"><title>Retypo password test</title><body style="background:#222;color:#eee">Password: <input id="p" type="password" autofocus><br>Visible copy: <span id="v"></span><script>p.oninput=()=>{v.textContent=p.value;document.title="PW:"+p.value}</script>', (New-Object Text.UTF8Encoding $false))
Start-Process chrome.exe -ArgumentList "--new-window", ([Uri]$page).AbsoluteUri
Start-Sleep 4
$p = Get-Process chrome | Where-Object { $_.MainWindowTitle -like "Retypo password test*" -or $_.MainWindowTitle -like "PW:*" } | Select-Object -First 1
$h = $p.MainWindowHandle
[TT]::Focus($h) | Out-Null
[TT]::SetLayout($h, "en")
[TT]::Type("ghbdtn rfr ltkf ", "ru", 70, 350) | Out-Null
Start-Sleep 1
$title = (Get-Process -Id $p.Id).MainWindowTitle
"password field: " + $(if ($title -like "PW:ghbdtn rfr ltkf *") { "OK, untouched" } else { "FAIL: $title" })
[TT]::Press(0x11, 0x57)

# 2. A window with no text field (like a game): keys arrive as plain key presses
$form = New-Object System.Windows.Forms.Form
$form.Text = "Retypo game-like test"; $form.KeyPreview = $true; $form.Width = 400; $form.Height = 200
$script:got = ""
$form.Add_KeyPress({ param($s, $e) $script:got += $e.KeyChar })
$form.Add_Shown({
    $script:t = New-Object System.Windows.Forms.Timer; $script:t.Interval = 500
    $script:t.Add_Tick({
        $script:t.Stop()
        [TT]::Focus($form.Handle) | Out-Null
        [TT]::SetLayout($form.Handle, "en")
        [TT]::Type("ghbdtn rfr ltkf ", "ru", 70, 350) | Out-Null
        $script:t2 = New-Object System.Windows.Forms.Timer; $script:t2.Interval = 1500; $script:t2.Add_Tick({ $script:t2.Stop(); $form.Close() }); $script:t2.Start()
    })
    $script:t.Start()
})
[System.Windows.Forms.Application]::Run($form)
"game-like window: " + $(if ($script:got -eq "ghbdtn rfr ltkf ") { "OK, untouched" } else { "FAIL: [$($script:got)]" })
