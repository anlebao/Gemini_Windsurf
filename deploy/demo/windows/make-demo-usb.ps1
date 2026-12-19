# make-demo-usb.ps1 v3 - nhung preseed + patch boot config len USB da ghi bang Rufus
#
# FLOW (chay 1 lan tren may Windows):
#   1. Chay Rufus (rufus-4.9.exe): Device=<USB>, Boot selection=debian-*-amd64-netinst.iso,
#      che do "Write in ISO Image mode" -> Start
#   2. Chay script nay (KHONG can admin):
#      powershell -ExecutionPolicy Bypass -File make-demo-usb.ps1
#   3. Cam USB vao may dich -> boot menu -> chon "Install" -> Enter -> tu dong 100%
#
# preseed: chon disk noi bo dau tien (khac o USB cai), wipe toan bo,
# DHCP auto, user vanan/Vanan@2026, openssh-server + ssh key, sudo NOPASSWD.

$ErrorActionPreference = 'Stop'
$SshPub = 'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIGPjgjKBLQ5BdrWf/ouCD+74LZsEBENT+FlqlrIxUWA9 devin@vanan-demo'
$BootArgs = ' auto=true priority=critical file=/cdrom/preseed.cfg'

# === 1. Tim volume USB co bo cai Debian (isolinux/) ===
$dl = $null
Get-Volume | Where-Object { $_.DriveLetter -and $_.DriveType -eq 'Removable' } | ForEach-Object {
    if (Test-Path "$($_.DriveLetter):\isolinux") { $script:dl = "$($_.DriveLetter):" }
}
if (-not $dl) {
    Get-Volume | Where-Object { $_.DriveLetter -and $_.FileSystem -eq 'FAT32' -and $_.FileSystemLabel -match 'DEBIAN' } | ForEach-Object {
        if (Test-Path "$($_.DriveLetter):\isolinux") { $script:dl = "$($_.DriveLetter):" }
    }
}
if (-not $dl) { throw "Khong thay USB cai Debian (Rufus ISO mode). Hay chay Rufus truoc." }
Write-Host "USB installer: $dl" -ForegroundColor Cyan

# === 2. preseed.cfg (single-quoted here-string: $ khong bi interpolate) ===
$preseed = @'
d-i debian-installer/locale string en_US.UTF-8
d-i keyboard-configuration/xkb-keymap select us

d-i netcfg/choose_interface select auto
d-i netcfg/get_hostname string vanan-demo
d-i netcfg/get_domain string
d-i hw-detect/load_firmware boolean true

d-i mirror/country string manual
d-i mirror/http/hostname string deb.debian.org
d-i mirror/http/directory string /debian
d-i mirror/http/proxy string

d-i clock-setup/utc boolean true
d-i time/zone string Asia/Ho_Chi_Minh
d-i clock-setup/ntp boolean true

d-i partman/early_command string usbdev="$(awk '$2=="/cdrom"{print $1}' /proc/mounts | sed -E 's/p?[0-9]+$//')"; for d in $(list-devices disk); do [ "$d" != "$usbdev" ] && debconf-set partman-auto/disk "$d" && break; done
d-i partman-auto/method string regular
d-i partman-auto/choose_recipe select atomic
d-i partman-basicfilesystems/no_swap boolean true
d-i partman-partitioning/confirm_write_new_label boolean true
d-i partman-lvm/device_remove_lvm boolean true
d-i partman-md/device_remove_md boolean true
d-i partman-lvm/confirm boolean true
d-i partman-lvm/confirm_nooverwrite boolean true
d-i partman/choose_partition select finish
d-i partman/confirm boolean true
d-i partman/confirm_nooverwrite boolean true

d-i passwd/root-login boolean false
d-i passwd/user-fullname string VanAn Demo
d-i passwd/username string vanan
d-i passwd/user-password password Vanan@2026
d-i passwd/user-password-again password Vanan@2026
d-i user-setup/allow-password-weak boolean true
d-i user-setup/encrypt-home boolean false

tasksel tasksel/first multiselect standard, ssh-server
d-i pkgsel/include string openssh-server sudo curl git ca-certificates wpasupplicant usb-modeswitch usb-modeswitch-data network-manager
d-i pkgsel/upgrade select none
popularity-contest popularity-contest/participate boolean false

d-i preseed/late_command string mkdir -p /target/home/vanan/.ssh; echo '@SSHPUB@' > /target/home/vanan/.ssh/authorized_keys; chmod 700 /target/home/vanan/.ssh; chmod 600 /target/home/vanan/.ssh/authorized_keys; chown -R 1000:1000 /target/home/vanan/.ssh; echo 'vanan ALL=(ALL) NOPASSWD:ALL' > /target/etc/sudoers.d/vanan; in-target systemctl enable ssh

d-i grub-installer/only_debian boolean true
d-i grub-installer/with_other_os boolean false
d-i grub-installer/bootdev string default
d-i finish-install/reboot_in_progress note
'@
$preseed = $preseed -replace '@SSHPUB@', $SshPub
[System.IO.File]::WriteAllText("$dl\preseed.cfg", ($preseed -replace "`r`n","`n"), (New-Object Text.UTF8Encoding $false))
Write-Host "preseed.cfg written -> $dl\preseed.cfg" -ForegroundColor Green

# === 3. Patch tat ca boot config (isolinux legacy + grub UEFI) ===
$patched = @()
Get-ChildItem "$dl" -Recurse -Include *.cfg -File | ForEach-Object {
    Set-ItemProperty $_.FullName -Name IsReadOnly -Value $false -ErrorAction SilentlyContinue
    $c = Get-Content $_.FullName -Raw
    if ($c -match 'file=/cdrom/preseed\.cfg') { return }
    $n = [regex]::Replace($c, '(?im)^([ \t]*(linux|append)[ \t]+.*)$', ('$1' + $BootArgs))
    if ($n -ne $c) {
        [System.IO.File]::WriteAllText($_.FullName, $n, (New-Object Text.UTF8Encoding $false))
        $patched += $_.Name
    }
}
if (-not $patched -and -not (Select-String -Path "$dl\isolinux\txt.cfg" -Pattern 'file=/cdrom') ) { throw "Khong patch duoc boot config nao!" }
$patched | ForEach-Object { Write-Host "patched: $_" -ForegroundColor Green }

Write-Host "`n=== USB SAN SANG ===" -ForegroundColor Green
Write-Host @"
1. Cam USB + cap LAN (hoac dien thoai tethering) vao may dich -> bat may -> boot menu (HP: Esc -> F9) -> chon USB
2. Menu Debian -> chon "Install" -> Enter -> TU DONG 100% (~20-30 phut)
3. Man hinh 'vanan-demo login:' = XONG -> SSH: ssh vanan@<IP> (pass: Vanan@2026)
"@ -ForegroundColor Cyan
