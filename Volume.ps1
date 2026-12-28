#requires -Version 7.4
[CmdletBinding(DefaultParameterSetName='Restore')]
param(
 [Parameter(Mandatory)][ValidatePattern('^[0-9]{4}$')][string]$Volume,
 [Parameter(Mandatory)][string]$Catalog,
 [Parameter(Mandatory)][string]$VolumePath,
 [Parameter(Mandatory,ParameterSetName='Pack')][string]$RecipientFile,
 [Parameter(Mandatory,ParameterSetName='Restore')][string]$Identity,
 [Parameter(ParameterSetName='Restore')][string]$NewDirectory,
 [Parameter(ParameterSetName='Restore')][string]$ScratchDirectory=[IO.Path]::GetTempPath(),
 [string]$Age='age'
)
$ErrorActionPreference='Stop'
$exe=(Get-Command -Name $Age -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
if(-not ('TaskVolumes' -as [type])){Add-Type -Path "$PSScriptRoot\TaskVolumes.cs"}
$cat=(Resolve-Path -LiteralPath $Catalog).ProviderPath
if ($PSCmdlet.ParameterSetName -eq 'Pack') {
 $file=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($VolumePath)
 $rec=(Resolve-Path -LiteralPath $RecipientFile).ProviderPath
 [TaskVolumes]::Pack($cat,$Volume,$exe,$rec,$file)
 Get-FileHash -Algorithm SHA256 -LiteralPath $file
 return
}
$key=(Resolve-Path -LiteralPath $Identity).ProviderPath
$encrypted=(Resolve-Path -LiteralPath $VolumePath).ProviderPath
$scratch=(Resolve-Path -LiteralPath $ScratchDirectory).ProviderPath
if((Get-Item -LiteralPath $scratch).Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Choose a local scratch directory without a directory link.'}
$local=Join-Path $scratch ('restore-'+[guid]::NewGuid().ToString('N')+'.zip')
$outDir=if($NewDirectory){$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($NewDirectory)}else{''}
if(Test-Path -LiteralPath $local){throw 'Scratch file already exists'}
try {
 & $exe -d -i $key -o $local $encrypted
 if($LASTEXITCODE -ne 0){throw 'Could not decrypt this volume.'}
 [TaskVolumes]::Check($cat,$Volume,$local,$outDir)
} finally {
 if(Test-Path -LiteralPath $local -PathType Leaf){Remove-Item -LiteralPath $local}
}
