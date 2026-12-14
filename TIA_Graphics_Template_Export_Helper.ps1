$ErrorActionPreference = "Stop"
$api = "C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48"
if (-not (Test-Path "$api\Siemens.Engineering.Base.dll")) { throw "TIA Portal V21 Openness API not found: $api" }
[Reflection.Assembly]::LoadFrom("$api\Siemens.Engineering.Base.dll") | Out-Null
foreach ($dll in @("Siemens.Engineering.Hmi.dll","Siemens.Engineering.WinCC.dll")) {
  $p = Join-Path $api $dll
  if (Test-Path $p) { try { [Reflection.Assembly]::LoadFrom($p) | Out-Null } catch {} }
}
$processes = [Siemens.Engineering.TiaPortal]::GetProcesses()
if (-not $processes -or $processes.Count -eq 0) { throw "Open TIA Portal V21 and your project first." }
Write-Host "TIA processes:"
$processes | ForEach-Object { Write-Host ("ID: " + $_.Id + " | " + $_.Mode) }
$pidText = Read-Host "Enter TIA process ID"
$proc = $processes | Where-Object { $_.Id -eq [int]$pidText } | Select-Object -First 1
if (-not $proc) { throw "TIA process ID not found." }
$portal = $proc.Attach()
$project = $portal.Projects | Select-Object -First 1
if (-not $project) { throw "No open project found." }

$providerType = $null
foreach ($asm in [AppDomain]::CurrentDomain.GetAssemblies()) {
  try {
    $providerType = $asm.GetTypes() | Where-Object { $_.Name -eq "GraphicsProvider" -and $_.FullName -like "*Siemens.Engineering*" } | Select-Object -First 1
    if ($providerType) { break }
  } catch {}
}
if (-not $providerType) { throw "Could not locate Siemens GraphicsProvider type in the loaded TIA Openness assemblies." }

$spInterface = $project.GetType().GetInterfaces() | Where-Object { $_.FullName -eq "Siemens.Engineering.IEngineeringServiceProvider" } | Select-Object -First 1
if (-not $spInterface) { throw "Project does not expose IEngineeringServiceProvider." }
$getService = $spInterface.GetMethods() | Where-Object { $_.Name -eq "GetService" -and $_.IsGenericMethod } | Select-Object -First 1
if (-not $getService) { throw "Generic GetService method not found." }
$service = $getService.MakeGenericMethod($providerType).Invoke($project, [object[]]@())
if (-not $service -or -not $service.Graphics) { throw "Graphics collection not available." }
$graphics = $service.Graphics
$template = $null
foreach ($g in $graphics) { $template = $g; break }
if (-not $template) { throw "No project graphics found. Import one SVG graphic into Project graphics first." }

$outDir = Join-Path ([Environment]::GetFolderPath("Desktop")) "TIA_Graphics_Template_Export"
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Path $outDir | Out-Null
$xmlPath = Join-Path $outDir "TIA_Graphics_Template.xml"
$exportMethod = $template.GetType().GetMethods() | Where-Object {
  $_.Name -eq "Export" -and $_.GetParameters().Count -eq 2 -and $_.GetParameters()[0].ParameterType -eq [System.IO.FileInfo]
} | Select-Object -First 1
if (-not $exportMethod) { throw "Graphic Export(FileInfo, ExportOptions) method not found." }
$exportMethod.Invoke($template, [object[]]@([System.IO.FileInfo]::new($xmlPath), [Siemens.Engineering.ExportOptions]::WithDefaults)) | Out-Null
if (-not (Test-Path $xmlPath)) { throw "TIA did not create the graphic XML export." }

$inventory = @()
Get-ChildItem $outDir -Recurse -File | ForEach-Object {
  $inventory += [pscustomobject]@{ RelativePath=$_.FullName.Substring($outDir.Length).TrimStart('\'); Length=$_.Length }
}
$report = [pscustomobject]@{
  Project = $project.Name
  TemplateGraphicName = $template.Name
  TemplateGraphicType = $template.GetType().FullName
  ExportXml = $xmlPath
  Files = $inventory
}
$report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $outDir "EXPORT_REPORT.json") -Encoding UTF8
$zipPath = Join-Path ([Environment]::GetFolderPath("Desktop")) "TIA_Graphics_Template_Export.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $outDir "*") -DestinationPath $zipPath -Force
Write-Host ""
Write-Host "SUCCESS: Exported one existing Project graphic as a safe template."
Write-Host "ZIP: $zipPath"
Write-Host "This helper only exports data. It does NOT change your TIA project."
