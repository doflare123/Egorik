$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '../artifacts'
$source = Join-Path $root 'tinyasr-src'
$output = Join-Path $root 'tinyasr-win-x64'
$revision = 'c2e03f26442ab2e4b9e14c3919a85eede2f86d84'
if ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64' -or $env:OS -ne 'Windows_NT') {
    throw 'Для эксперимента требуется Windows x64.'
}
if (!(Test-Path $source)) {
    git clone --filter=blob:none --no-checkout https://github.com/dkaraush/tinyasr.git $source
    if ($LASTEXITCODE) { throw 'Не удалось получить исходники TinyASR.' }
}
git -C $source sparse-checkout set src
if ($LASTEXITCODE) { throw 'Ошибка sparse-checkout.' }
git -C $source checkout --detach $revision
if ($LASTEXITCODE) { throw 'Недоступна нужная версия TinyASR.' }
cargo rustc --manifest-path "$source/Cargo.toml" --offline --release --features c-api --lib --crate-type cdylib --target x86_64-pc-windows-msvc
if ($LASTEXITCODE) { throw 'Ошибка сборки TinyASR.' }
New-Item -ItemType Directory -Force $output | Out-Null
Copy-Item "$source/target/x86_64-pc-windows-msvc/release/tinyasr.dll" $output
Copy-Item "$source/LICENSE" "$output/tinyasr-LICENSE.txt"
