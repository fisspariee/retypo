# Builds dist\FixIt.exe (single file, no console window).
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

# Only bundle the en / ru / uk word lists (all languages would add ~50 MB).
$wf = python -c "import wordfreq,os;print(os.path.join(os.path.dirname(wordfreq.__file__),'data'))"
$data = @()
foreach ($size in "large", "small") {
    foreach ($lang in "en", "ru", "uk") {
        $data += "--add-data"; $data += "$wf\${size}_$lang.msgpack.gz;wordfreq\data"
    }
}

python -m PyInstaller --noconfirm --onefile --windowed --name FixIt `
    --hidden-import pystray._win32 `
    @data `
    main.py
Write-Host "Done: dist\FixIt.exe (config.json is created next to it on first run)"
