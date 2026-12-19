# 从源码生成免安装单文件和当前用户安装包。需要 .NET 10 SDK 与 WiX 5。
param([string]$Wix="wix")
$ErrorActionPreference='Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet build tests -c Release -v:q
    if($LASTEXITCODE -ne 0){throw '测试项目编译失败'}
    dotnet tests/bin/Release/net10.0-windows/QingYi.Tests.dll
    if($LASTEXITCODE -ne 0){throw '测试未通过'}
    dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o artifacts/portable
    if($LASTEXITCODE -ne 0){throw '生成免安装版本失败'}
    New-Item -Path dist -ItemType Directory -Force | Out-Null
    Copy-Item -LiteralPath artifacts/portable/QingYi.exe -Destination dist/QingYi.exe -Force
    Copy-Item -LiteralPath packaging/THIRD-PARTY-NOTICES.txt -Destination dist -Force
    & $Wix build packaging/Product.wxs -arch x64 -intermediateFolder artifacts/wix -pdbtype none -o dist/QingYi-Setup-x64.msi
    if($LASTEXITCODE -ne 0){throw '创建安装包失败'}
    Get-FileHash -Algorithm SHA256 -LiteralPath dist/QingYi.exe,dist/QingYi-Setup-x64.msi | ForEach-Object {
        # 每行保留哈希与文件名，方便校验发布包。
        "$($_.Hash)  $(Split-Path $_.Path -Leaf)"
    } | Set-Content dist/SHA256SUMS.txt -Encoding ascii
    Get-ChildItem dist | Format-Table Name,Length
} finally {Pop-Location}
