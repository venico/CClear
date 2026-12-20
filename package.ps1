param([switch]$SkipBuild)
$ErrorActionPreference = 'Stop'
if (-not $SkipBuild) { & (Join-Path $PSScriptRoot 'build.ps1') -Test }
$build = Join-Path $PSScriptRoot 'build'
$app = Get-Item -LiteralPath (Join-Path $build 'CClear.exe')
$version = $app.VersionInfo.ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $app.VersionInfo.ProductName -ne 'CClear') { throw 'Invalid product metadata' }
$release = Join-Path $PSScriptRoot "dist\v$version"
[void][IO.Directory]::CreateDirectory($release)
$work = New-Item -ItemType Directory -Path (Join-Path $build ('package-' + [guid]::NewGuid().ToString('N')))
$base = "CClear-v$version-x64"
$msi = Join-Path $work.FullName "$base.msi"
$cab = Join-Path $work.FullName 'app.cab'
$icon = Join-Path $build 'clean.ico'
$guid = [guid]::NewGuid().ToString('B').ToUpperInvariant()
$product = [guid]::NewGuid().ToString('B').ToUpperInvariant()
$upgrade = '{93F0C324-7AEA-46AA-B036-6F668713B9EC}'
$component = '{BF5722CA-2A77-4B2D-9C78-CC64159DB726}'

# Use the Windows Installer automation interface; no external packaging dependency.
function Invoke-InstallerMember($Object, $Member, $Action, [object[]]$Arguments) {
    $raw = [object[]]::new($Arguments.Count)
    for ($i = 0; $i -lt $Arguments.Count; $i++) { $raw[$i]=$Arguments[$i].PSObject.BaseObject }
    try { $Object.GetType().InvokeMember($Member, $Action, $null, $Object, $raw) }
    catch { throw "$Member failed at line $($MyInvocation.ScriptLineNumber): $($_.Exception.Message)" }
}
function Invoke-InstallerSql([string]$Sql, $Record=$null) {
    try {
        $view = Invoke-InstallerMember $database 'OpenView' 'InvokeMethod' @($Sql)
        if ($null -eq $Record) {
            [void](Invoke-InstallerMember $view 'Execute' 'InvokeMethod' @())
        } else {
            [void](Invoke-InstallerMember $view 'Execute' 'InvokeMethod' @($Record))
        }
        [void](Invoke-InstallerMember $view 'Close' 'InvokeMethod' @())
    } catch { throw "MSI statement failed: $Sql  $($_.Exception.Message)" }
}
function Add-InstallerPayload($Sql, $Path) {
    $record = Invoke-InstallerMember $installer 'CreateRecord' 'InvokeMethod' @(1)
    [void](Invoke-InstallerMember $record 'SetStream' 'InvokeMethod' @(1,$Path))
    Invoke-InstallerSql $Sql $record
}
function Add-InstallerRow($Table, $Columns, $Values) {
    $names = ($Columns.Split(',') | ForEach-Object { [char]96 + $_ + [char]96 }) -join ','
    $fields = ($Values | ForEach-Object {
        if ($_ -is [int]) { $_.ToString() } else { "'" + $_.ToString().Replace("'","''") + "'" }
    }) -join ','
    Invoke-InstallerSql ('INSERT INTO `' + $Table + '` (' + $names + ') VALUES (' + $fields + ')')
}

Push-Location -LiteralPath $work.FullName
try {
    Copy-Item -LiteralPath $app.FullName -Destination '.\CClearExe'
    & "$env:SystemRoot\System32\makecab.exe" /D CompressionType=MSZIP CClearExe app.cab | Out-Null
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $cab)) { throw 'Cabinet creation failed' }
    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = Invoke-InstallerMember $installer 'OpenDatabase' 'InvokeMethod' @($msi,3)
    $summary = Invoke-InstallerMember $database 'SummaryInformation' 'GetProperty' @(20)
    $fields = @{1=[int16]1252;2='Installation Database';3='CClear';4='venico';7='x64;1033';9=$guid;14=500;15=2;18='CClear';19=2}
    foreach ($key in $fields.Keys) {
        [void](Invoke-InstallerMember $summary 'Property' 'SetProperty' @($key,$fields[$key]))
    }
    [void](Invoke-InstallerMember $summary 'Persist' 'InvokeMethod' @())
    $tables = @(
        'CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) NOT NULL LOCALIZABLE PRIMARY KEY `Property`)',
        'CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)',
        'CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)',
        'CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)',
        'CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)',
        'CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), `Language` CHAR(20), `Attributes` SHORT, `Sequence` SHORT NOT NULL PRIMARY KEY `File`)',
        'CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` SHORT NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)',
        'CREATE TABLE `Icon` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)',
        'CREATE TABLE `Shortcut` (`Shortcut` CHAR(72) NOT NULL, `Directory_` CHAR(72) NOT NULL, `Name` CHAR(128) NOT NULL LOCALIZABLE, `Component_` CHAR(72) NOT NULL, `Target` CHAR(72) NOT NULL, `Arguments` CHAR(255), `Description` CHAR(255) LOCALIZABLE, `Hotkey` SHORT, `Icon_` CHAR(72), `IconIndex` SHORT, `ShowCmd` SHORT, `WkDir` CHAR(72) PRIMARY KEY `Shortcut`)',
        'CREATE TABLE `LaunchCondition` (`Condition` CHAR(255) NOT NULL, `Description` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Condition`)',
        'CREATE TABLE `Upgrade` (`UpgradeCode` CHAR(38) NOT NULL, `VersionMin` CHAR(20), `VersionMax` CHAR(20), `Language` CHAR(255), `Attributes` LONG NOT NULL, `Remove` CHAR(255), `ActionProperty` CHAR(72) NOT NULL PRIMARY KEY `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`)',
        'CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
    )
    foreach ($table in $tables) { Invoke-InstallerSql $table }
    $props = @{ProductName='CClear';ProductCode=$product;ProductVersion=$version;Manufacturer='venico';ProductLanguage='1033';
        ALLUSERS='1';LIMITUI='1';ARPNOMODIFY='1';ARPPRODUCTICON='CClear.ico';UpgradeCode=$upgrade;SecureCustomProperties='OLDCCLEAR;NEWCCLEAR';
        ARPURLINFOABOUT='https://github.com/venico/CClear'}
    foreach ($key in $props.Keys) { Add-InstallerRow Property 'Property,Value' @($key,$props[$key]) }
    Add-InstallerRow Directory 'Directory,DefaultDir' @('TARGETDIR','SourceDir')
    Add-InstallerRow Directory 'Directory,Directory_Parent,DefaultDir' @('ProgramFiles64Folder','TARGETDIR','.')
    Add-InstallerRow Directory 'Directory,Directory_Parent,DefaultDir' @('ProgramMenuFolder','TARGETDIR','.')
    Add-InstallerRow Directory 'Directory,Directory_Parent,DefaultDir' @('INSTALLDIR','ProgramFiles64Folder','CClear')
    Add-InstallerRow Feature 'Feature,Title,Display,Level,Directory_,Attributes' @('Main','CClear',1,1,'INSTALLDIR',0)
    Add-InstallerRow Component 'Component,ComponentId,Directory_,Attributes,KeyPath' @('Program',$component,'INSTALLDIR',256,'CClearExe')
    Add-InstallerRow FeatureComponents 'Feature_,Component_' @('Main','Program')
    Add-InstallerRow File 'File,Component_,FileName,FileSize,Version,Attributes,Sequence' @('CClearExe','Program','CClear.exe',[int]$app.Length,$app.VersionInfo.FileVersion,512,1)
    Add-InstallerRow Media 'DiskId,LastSequence,Cabinet' @(1,1,'#app.cab')
    Add-InstallerRow Shortcut 'Shortcut,Directory_,Name,Component_,Target,Description,ShowCmd,WkDir' @('StartCClear','ProgramMenuFolder','CClear','Program','[#CClearExe]','CClear',1,'INSTALLDIR')
    Add-InstallerPayload 'INSERT INTO `_Streams` (`Name`,`Data`) VALUES (''app.cab'',?)' $cab
    Add-InstallerPayload 'INSERT INTO `Icon` (`Name`,`Data`) VALUES (''CClear.ico'',?)' $icon
    Add-InstallerRow Upgrade 'UpgradeCode,VersionMin,VersionMax,Attributes,ActionProperty' @($upgrade,'0.0.0',$version,768,'OLDCCLEAR')
    Add-InstallerRow Upgrade 'UpgradeCode,VersionMin,Attributes,ActionProperty' @($upgrade,$version,2,'NEWCCLEAR')
    Add-InstallerRow LaunchCondition 'Condition,Description' @('Installed OR NOT NEWCCLEAR','A newer version of CClear is already installed.')
    $actions = [ordered]@{FindRelatedProducts=25;LaunchConditions=100;CostInitialize=800;FileCost=900;CostFinalize=1000;
        InstallValidate=1400;InstallInitialize=1500;RemoveExistingProducts=1510;ProcessComponents=1600;UnpublishFeatures=1800;
        RemoveShortcuts=3200;RemoveFiles=3500;InstallFiles=4000;CreateShortcuts=4500;RegisterUser=6000;RegisterProduct=6100;
        PublishFeatures=6300;PublishProduct=6400;InstallFinalize=6600}
    foreach ($key in $actions.Keys) { Add-InstallerRow InstallExecuteSequence 'Action,Sequence' @($key,$actions[$key]) }
    Invoke-InstallerSql 'CREATE TABLE `AdminExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)'
    $admin = [ordered]@{CostInitialize=800;FileCost=900;CostFinalize=1000;InstallValidate=1400;InstallInitialize=1500;InstallAdminPackage=3900;InstallFiles=4000;InstallFinalize=6600}
    foreach ($key in $admin.Keys) { Add-InstallerRow AdminExecuteSequence 'Action,Sequence' @($key,$admin[$key]) }
    [void](Invoke-InstallerMember $database 'Commit' 'InvokeMethod' @())
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($summary)
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($database)
    [GC]::Collect()
    [GC]::WaitForPendingFinalizers()
    Copy-Item -LiteralPath $msi -Destination (Join-Path $release "$base.msi") -Force
    Copy-Item -LiteralPath $app.FullName -Destination (Join-Path $release "$base.exe") -Force
    $checksums = foreach ($file in @("$base.exe","$base.msi")) {
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $release $file)).Hash.ToLowerInvariant()
        "$hash  $file"
    }
    [IO.File]::WriteAllLines((Join-Path $release 'SHA256SUMS.txt'),[string[]]$checksums,[Text.Encoding]::ASCII)
    Write-Output $checksums
} finally {
    Pop-Location
}
