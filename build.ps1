param([switch]$Test,[switch]$Publish)
$ErrorActionPreference='Stop'
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
Push-Location -LiteralPath $PSScriptRoot
try {
    $output = Join-Path $PSScriptRoot 'build'
    if (-not (Test-Path -LiteralPath $output)) { New-Item -Path $output -ItemType Directory | Out-Null }
    & '.\src\BuildIcon.ps1' -OutputDirectory $output
    $common = @('/nologo','/codepage:65001','/platform:x64','/optimize+','/warnaserror+',
        "/r:$framework\WPF\PresentationCore.dll","/r:$framework\WPF\PresentationFramework.dll",
        "/r:$framework\WPF\WindowsBase.dll","/r:$framework\System.Xaml.dll",
        '/resource:src\Main.xaml,Main.xaml','/win32icon:build\clean.ico','/resource:build\clean.ico,clean.ico',
        '/resource:src\Bubble.png,Bubble.png',
        '/resource:docs\QingIcon.txt,QingIcon.txt',
        'src\Files.cs','src\Rules.cs','src\Scan.cs','src\Desktop.cs','src\Views.cs')
    & "$framework\csc.exe" /target:winexe /win32manifest:src\app.manifest /out:build\CClear.exe @common src\Program.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    if ($Test -or $Publish) {
        & "$framework\csc.exe" /target:exe /define:TESTS /out:build\Tests.exe @common tests\Tests.cs
        if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
        & '.\build\Tests.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
        $linkTest = New-Item -ItemType Directory -Path (Join-Path $output ('link-' + [guid]::NewGuid().ToString('N')))
        $linkPath = Join-Path $linkTest.FullName 'linked'
        $link = New-Item -ItemType Junction -Path $linkPath -Target (Join-Path $PSScriptRoot 'src')
        try {
            & '.\build\Tests.exe' check-link $link.FullName
            if ($LASTEXITCODE -ne 0) { throw 'Junction test failed' }
        } finally {
            if ((Get-Item -LiteralPath $linkPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                [IO.Directory]::Delete($linkPath, $false)
            }
            [IO.Directory]::Delete($linkTest.FullName, $false)
        }
    }
    if ($Publish) {
        Copy-Item -LiteralPath '.\build\CClear.exe' -Destination '.\CClear.exe' -Force
        Copy-Item -LiteralPath '.\build\clean.ico' -Destination '.\clean.ico' -Force
        if ((Get-FileHash -LiteralPath '.\build\CClear.exe').Hash -ne (Get-FileHash -LiteralPath '.\CClear.exe').Hash) { throw 'Publish failed' }
    }
    Get-Item -LiteralPath '.\build\CClear.exe' | Select-Object FullName,Length
} finally {
    Pop-Location
}
