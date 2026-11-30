# Writes from-windows.lotuspolicy, the policy file that vm-test.sh imports to show
# that a file made on Windows opens on Linux. Run it on Windows after build.ps1,
# and only when the file format changes. The passphrase is in vm-test.sh too.
Add-Type -Path (Join-Path $PSScriptRoot '..\..\src\Lotus.Guard\bin\Release\Lotus.Core.dll')
$policy = New-Object Lotus.Core.Policy
$policy.Armed = $true
$policy.Storage = [Lotus.Core.StorageMode]::Block
$policy.HoldWhileLocked = $true
$entry = New-Object Lotus.Core.TrustEntry
$entry.Kind = [Lotus.Core.TrustKind]::Device
# The stick the test machine gets from QEMU, by the serial number the test gives it.
$entry.Id = 'USB\VID_46F4&PID_0001\LOTUSSTICK4'
$entry.Name = 'A stick trusted on Windows'
$entry.AddedUtc = [DateTime]::SpecifyKind([DateTime]'2026-11-30T09:00:00', 'Utc')
[void]$policy.AddTrust($entry)
$vendor = New-Object Lotus.Core.TrustEntry
$vendor.Kind = [Lotus.Core.TrustKind]::Vendor
$vendor.Id = 'VID_0403'
$vendor.Name = 'Serial adapters from Windows'
$vendor.AddedUtc = $entry.AddedUtc
[void]$policy.AddTrust($vendor)
$bytes = [Lotus.Core.PolicyFile]::Seal($policy, 'made on windows 2026', [DateTime]::SpecifyKind([DateTime]'2026-11-30T09:00:00', 'Utc'))
$target = Join-Path $PSScriptRoot 'from-windows.lotuspolicy'
[IO.File]::WriteAllBytes($target, $bytes)
$back = [Lotus.Core.PolicyFile]::Open([IO.File]::ReadAllBytes($target), 'made on windows 2026')
"written: $($bytes.Length) bytes, opens with $($back.Policy.Trusted.Count) entries, written by $($back.Version)"
