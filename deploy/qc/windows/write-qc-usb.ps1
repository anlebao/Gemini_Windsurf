# write-qc-usb.ps1 — ELEVATED: format USB + copy Debian ISO contents (UEFI bootable)
# Chay qua make wrapper hoac truc tiep voi admin. Sau do chay make-qc-usb.ps1 (no admin).
# LUON ghi log de verify. USB target: removable disk dau tien.
param()
$ErrorActionPreference = 'Stop'
$log = "$env:TEMP\write-qc-usb.log"
Start-Transcript -Path $log -Force | Out-Null
try {
    # 1. Tim USB removable
    $usb = Get-Disk | Where-Object { $_.BusType -eq 'USB' } | Sort-Object Number | Select-Object -First 1
    if (-not $usb) { throw "Khong thay USB disk nao (BusType=USB)" }
    Write-Host "USB disk: Number=$($usb.Number) Size=$([math]::Round($usb.Size/1GB,1))GB Model=$($usb.Model)"

    # 2. Wipe + partition FAT32 (max 32GB theo gioi han FAT32 Windows)
    Write-Host "Cleaning disk $($usb.Number)..."
    Clear-Disk -Number $usb.Number -RemoveData -RemoveOEM -Confirm:$false -ErrorAction SilentlyContinue
    $size = $usb.Size
    if ($size -gt 32GB) { $size = 32GB }
    if ($usb.Size -gt 32GB) {
        $part = New-Partition -DiskNumber $usb.Number -Size 32GB -AssignDriveLetter -ErrorAction Stop
    } else {
        $part = New-Partition -DiskNumber $usb.Number -UseMaximumSize -AssignDriveLetter -ErrorAction Stop
    }
    Write-Host "Partition created: $($part.DriveLetter):"
    Format-Volume -DriveLetter $part.DriveLetter -FileSystem FAT32 -NewFileSystemLabel 'DEBIANQC' -Confirm:$false -Force | Out-Null
    Write-Host "Formatted FAT32 label DEBIANQC"

    # 3. Mount ISO + copy contents
    $iso = "$env:USERPROFILE\qc-usb-build\debian-13.8.0-amd64-netinst.iso"
    if (-not (Test-Path $iso)) { throw "Khong thay ISO: $iso" }
    Write-Host "Mounting ISO..."
    $mp = Mount-DiskImage -ImagePath $iso -PassThru
    $isoVol = ($mp | Get-Volume)
    $isoSrc = "$($isoVol.DriveLetter):\"
    Write-Host "Copying $isoSrc -> $($part.DriveLetter):\  (794MB, vai phut...)"
    robocopy $isoSrc "$($part.DriveLetter):\" /E /NFL /NDL /NJH /NP /R:1 /W:1 | Out-Null
    Write-Host "Copy done."

    # 4. Verify isolinux + efi
    $ok1 = Test-Path "$($part.DriveLetter):\isolinux"
    $ok2 = Test-Path "$($part.DriveLetter):\efi\boot\bootx64.efi"
    Write-Host "isolinux: $ok1 | efi boot: $ok2"
    Dismount-DiskImage -ImagePath $iso | Out-Null
    if (-not $ok2) { throw "Thieu EFI bootloader — USB se khong boot duoc" }

    # 5. SUCCESS
    Write-Host "`n=== WRITE-OK ===" -ForegroundColor Green
    Write-Host "Tiep theo: powershell -ExecutionPolicy Bypass -File deploy/qc/windows/make-qc-usb.ps1"
}
catch {
    Write-Host "WRITE-FAIL: $_" -ForegroundColor Red
    exit 1
}
finally { Stop-Transcript | Out-Null }
