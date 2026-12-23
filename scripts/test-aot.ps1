param(
	[string]$Runtime = "win-x64",
	[string[]]$Samples = @()
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot "test-helpers.ps1")
Add-VisualStudioInstaller
# In MB, about 1 more than Hello takes, to notice when every application links something only some use.
$helloLimits = @{ "win-x64" = 7.6; "win-arm64" = 8.2; "linux-x64" = 9.8; "linux-arm64" = 9.4; "osx-arm64" = 6.7; "osx-x64" = 6.9 }
$Samples = @($Samples -split "," | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($Samples.Count -eq 0) {
	$Samples = @(Get-ChildItem (Join-Path $root "samples/*/*/*.*proj") | ForEach-Object { "$($_.Directory.Parent.Name)/$($_.Directory.Name)" })
}
foreach ($sample in $Samples) {
	$name = Split-Path $sample -Leaf
	$output = Join-Path $root "artifacts/aot/$Runtime/$sample"
	Remove-Item -Recurse -Force $output -ErrorAction SilentlyContinue
	$log = dotnet publish (Join-Path $root "samples/$sample") -c Release -r $Runtime -o $output -nologo 2>&1
	$log | Write-Host
	if ($LASTEXITCODE -ne 0) { throw "Publishing the $sample sample failed." }
	$warnings = @($log | Select-String "warning IL\d+" | Select-Object -ExpandProperty Line -Unique)
	if ($warnings.Count -gt 0) { throw "Publishing the $sample sample gave trim or AOT warnings:`n$($warnings -join "`n")" }
	$executable = Get-PublishedExecutable $output $name "The published $sample sample"
	Test-Smoke $executable "The published $sample sample"
	$size = [math]::Round((Get-Item $executable).Length / 1MB, 1)
	Write-Host "The Native AOT $sample sample for $Runtime started and exited cleanly. It is $size MB."
	if ($sample -eq "csharp/Hello" -and $helloLimits.ContainsKey($Runtime) -and $size -gt $helloLimits[$Runtime]) {
		throw "The $sample sample is over its limit of $($helloLimits[$Runtime]) MB. Check what the executable now links, or raise the limit in test-aot.ps1."
	}
}
