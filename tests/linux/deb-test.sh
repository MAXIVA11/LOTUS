#!/usr/bin/env bash
# Tests the Debian package on a real Linux kernel with USB devices that QEMU emulates.
#
#   tests/linux/deb-test.sh dist/lotus-usb_<version>_amd64.deb dist/linux/lotus-<version>-linux-x64 [work folder]
#
# It boots the same Ubuntu machine as vm-test.sh and goes through the life of
# the package with apt: install, update, remove, install again, purge. The
# release folder is there for one case, a computer where LOTUS was installed
# from the tar.gz archive before the package came.
#
# Needs dpkg-deb on top of what tests/linux/vm-lib.sh lists.
set -u

deb=${1:?"Give the Debian package."}
deb=$(cd "$(dirname "$deb")" && pwd)/$(basename "$deb")
package=${2:?"Give the folder with the unpacked LOTUS release."}
package=$(cd "$package" && pwd)
here=$(cd "$(dirname "$0")" && pwd)
work=${3:-$(mktemp -d /tmp/lotus-deb.XXXXXX)}
mkdir -p "$work"
. "$here/vm-lib.sh"

# Runs apt-get in the machine the way a script would and shows what it printed.
apt() {
    apt_output=$(g "sudo NEEDRESTART_SUSPEND=1 DEBIAN_FRONTEND=noninteractive apt-get $* 2>&1")
    apt_status=$?
    printf '%s\n' "$apt_output" | sed -e '/^(Reading database/d' -e 's/^/    /'
}

# apt_said "what is expected" "text"   passes when apt succeeded and printed the text.
apt_said() {
    if [ "$apt_status" = 0 ] && printf '%s' "$apt_output" | grep -q -- "$2"; then ok "$1"; else bad "$1" "apt-get ended with $apt_status"; fi
}

# on_host "what is expected" command...   passes when the command succeeds on this computer.
on_host() {
    local what=$1 output
    shift
    if output=$("$@" 2>&1); then ok "$what"; else bad "$what" "$(printf '%s' "$output" | tail -n 6)"; fi
}

STICK1=LOTUSSTICK1
STICK2=LOTUSSTICK2
KBD=LOTUSKBD1
SERIAL=LOTUSSERIAL1

nothing_left="! test -e /usr/bin/lotus && ! test -e /usr/lib/systemd/system/lotus.service && ! test -e /usr/share/man/man8/lotus.8.gz && ! test -e /usr/share/doc/lotus-usb && ! test -e /etc/udev/rules.d/99-lotus-readonly.rules && ! test -L /etc/systemd/system/multi-user.target.wants/lotus.service && ! sudo test -e /run/lotus && ! sudo test -e /var/cache/lotus && ! sudo test -e /var/lib/lotus/secure"

# ---------------------------------------------------------------- the package

section "The package"
for tool in dpkg-deb cmp; do
    command -v "$tool" >/dev/null 2>&1 || { echo "Missing: $tool"; exit 2; }
done
[ -f "$deb" ] || { echo "Missing: $deb"; exit 2; }
for file in lotus install.sh; do
    [ -f "$package/$file" ] || { echo "Missing in the release folder: $file"; exit 2; }
done

version=$(dpkg-deb -f "$deb" Version)
dpkg-deb --info "$deb" | sed 's/^/    /'
rm -rf "$work/unpacked"
dpkg-deb -R "$deb" "$work/unpacked"
on_host "it is called lotus-usb and is for amd64" test "$(dpkg-deb -f "$deb" Package) $(dpkg-deb -f "$deb" Architecture)" = "lotus-usb amd64"
on_host "its version is the version of the release" test "lotus-$version-linux-x64" = "$(basename "$package")"
on_host "the program in it is the one in the tar.gz archive" cmp "$work/unpacked/usr/bin/lotus" "$package/lotus"
files=$(cd "$work/unpacked" && find . -path ./DEBIAN -prune -o -type f -print | sort | tr '\n' ' ')
on_host "it holds the program, the service file, the manual page, the copyright and the changelog" test "$files" = \
    "./usr/bin/lotus ./usr/lib/systemd/system/lotus.service ./usr/share/doc/lotus-usb/changelog.gz ./usr/share/doc/lotus-usb/copyright ./usr/share/man/man8/lotus.8.gz "
on_host "the service file starts the program where the package puts it" grep -qx 'ExecStart=/usr/bin/lotus daemon' "$work/unpacked/usr/lib/systemd/system/lotus.service"

# The same package under a higher version number, to update to.
next="$version+test"
sed -i "s/^Version: .*/Version: $next/" "$work/unpacked/DEBIAN/control"
dpkg-deb -Zxz --root-owner-group --build "$work/unpacked" "$work/lotus-usb-next.deb" >/dev/null \
    || { echo "Could not pack the package for the update."; exit 2; }

# ---------------------------------------------------------------- the machine

section "Starting the test machine"
prepare_machine
start_machine
scp "${scp_options[@]}" -r "$package" lotus@127.0.0.1:release
scp "${scp_options[@]}" "$deb" lotus@127.0.0.1:lotus-usb.deb
scp "${scp_options[@]}" "$work/lotus-usb-next.deb" lotus@127.0.0.1:lotus-usb-next.deb
scp "${scp_options[@]}" "$here/guest-tool.sh" lotus@127.0.0.1:t
g "sudo install -m 0755 t /usr/local/bin/t"
load_usb_storage

# ---------------------------------------------------------------- installing

section "Installing with apt"
apt install -y ./lotus-usb.deb
apt_said "apt installs the package and says LOTUS is disarmed" "It is disarmed, so nothing is blocked yet"
check "dpkg has it as installed, in this version" "[ \"\$(dpkg-query -W -f='\${Status} \${Version}' lotus-usb)\" = 'install ok installed $version' ]"
check "the daemon is running under systemd, from /usr/bin" "systemctl is-active --quiet lotus && [ \"\$(sudo readlink /proc/\$(pidof lotus)/exe)\" = /usr/bin/lotus ]"
check "the daemon starts with the computer" "systemctl is-enabled --quiet lotus"
check "a new installation is disarmed, allows storage and every device, and trusts nothing" "t json 'not d.armed and not d.lockdown and d.storage == \"allow\" and d.usb == \"allow\" and not d.strict and d.trusted == 0'"
check "the control socket belongs to root alone" "[ \"\$(sudo stat -c '%a %U' /run/lotus/control.sock)\" = '600 root' ]"
check "the folders LOTUS keeps its files in belong to root alone" "[ \"\$(sudo stat -c '%a %U' /var/lib/lotus)\" = '700 root' ] && [ \"\$(sudo stat -c '%a %U' /var/lib/lotus/secure)\" = '700 root' ]"
check "the daemon runs without any capability" "grep -q 'CapEff:[[:space:]]*0000000000000000' /proc/\$(pidof lotus)/status"
check "nothing was put into /usr/local or /etc/systemd/system" "! test -e /usr/local/bin/lotus && ! test -e /usr/local/sbin/lotus-uninstall && ! test -e /etc/systemd/system/lotus.service"
check "the note that told the two halves of the installation apart is gone" "! sudo test -e /var/lib/lotus/installing"
check "dpkg finds every file of the package as it was packed" "[ -z \"\$(sudo dpkg --verify lotus-usb)\" ]"
check "man has a page for lotus with the list of commands" "man -w lotus >/dev/null && zcat /usr/share/man/man8/lotus.8.gz | grep -q 'lotus release'"

section "The installed package blocks a stick"
plug s1 usb-storage 1 drive=disk1 serial=$STICK1
plug k1 usb-kbd 2 serial=$KBD
check "disarmed, the stick runs and has its disk" "t present $STICK1 && t wait-auth $STICK1 1 && t wait-block $STICK1"
check "storage is blocked and LOTUS is armed" "sudo lotus storage block --yes && sudo lotus arm --yes && sudo lotus status | grep -q ARMED"
check "the stick is switched off and its disk is gone" "t wait-auth $STICK1 0 && t wait-no-block $STICK1"
check "the keyboard keeps working" "t auth $KBD | grep -qx 1 && t configured $KBD"
check "switching strict mode on shuts every controller" "sudo lotus strict on && t wait-defaults 0"
g "sudo dmesg -C"
plug s2 usb-storage 3 drive=disk2 serial=$STICK2
check "the kernel sees a second stick" "t present $STICK2"
sleep 4
check "it never runs" "t auth $STICK2 | grep -qx 0 && t not-configured $STICK2 && t no-block $STICK2 && ! t switched-on $STICK2"
check "a vendor is put on the trusted list, to have something to keep" "sudo lotus trust vendor 0403 --name 'Serial adapters' && t json 'd.trusted == 1'"

# ---------------------------------------------------------------- updating

section "Updating to a newer package"
pid=$(g "pidof lotus")
apt install -y ./lotus-usb-next.deb
apt_said "apt installs the newer package, which says the policy is unchanged" "Your policy is unchanged"
check "dpkg has the newer version" "[ \"\$(dpkg-query -W -f='\${Status} \${Version}' lotus-usb)\" = 'install ok installed $next' ]"
check "the daemon was restarted" "systemctl is-active --quiet lotus && [ \"\$(pidof lotus)\" != '$pid' ]"
check "it still starts with the computer" "systemctl is-enabled --quiet lotus"
check "the policy is the one from before: armed, storage blocked, strict mode, one trusted vendor" "t json 'd.armed and d.storage == \"block\" and d.strict and d.trusted == 1' && sudo lotus trusted | grep -q 'WHOLE VENDOR *Serial adapters'"
check "both sticks are off and the controllers are shut" "t auth $STICK1 | grep -qx 0 && t auth $STICK2 | grep -qx 0 && [ \"\$(t defaults)\" = '0 ' ]"
check "the second stick was not let in at any moment of the update" "! t switched-on $STICK2"

section "An update leaves the service the way the administrator has it"
g "sudo systemctl disable lotus >/dev/null 2>&1"
pid=$(g "pidof lotus")
apt install -y --reinstall ./lotus-usb-next.deb
apt_said "the package is installed over itself" "Your policy is unchanged"
check "a service that was switched off for the next start stays that way" "! systemctl is-enabled --quiet lotus"
check "the daemon, which was running, runs again as a new process" "systemctl is-active --quiet lotus && [ \"\$(pidof lotus)\" != '$pid' ]"
g "sudo systemctl stop lotus"
apt install -y --reinstall ./lotus-usb-next.deb
apt_said "installed over itself once more, it says the daemon was left alone" "was not running and was left that way"
check "a daemon that was stopped stays stopped" "! systemctl is-active --quiet lotus && ! pidof lotus"
check "the sticks are still off" "t auth $STICK1 | grep -qx 0 && t auth $STICK2 | grep -qx 0"
g "sudo systemctl enable --now lotus >/dev/null 2>&1"
check "switched on and started again by hand, LOTUS is armed as before" "sudo lotus status | grep -q ARMED && t json 'd.trusted == 1'"

# ---------------------------------------------------------------- the store

section "The policy store is damaged"
g "sudo systemctl stop lotus; sudo sh -c 'for f in /var/lib/lotus/secure/policy.dat*; do printf XXXX | dd of=\$f bs=1 seek=200 conv=notrunc 2>/dev/null; done'; sudo systemctl start lotus; sleep 2"
check "a store that was changed locks LOTUS down" "sudo lotus status | grep -q 'LOCKED DOWN'"
check "locked down, both sticks are off" "t wait-auth $STICK1 0 && t auth $STICK2 | grep -qx 0"
apt install -y --reinstall ./lotus-usb-next.deb
apt_said "installing the package again resets it and says so" "was reset"
check "LOTUS is disarmed and trusts nothing" "t json 'not d.armed and not d.lockdown and d.trusted == 0'"
check "every device is on and the controllers are open" "t wait-auth $STICK1 1 && t wait-auth $STICK2 1 && t all-on && t wait-defaults 1"

# The same without the package file at hand: dpkg-reconfigure runs the
# package's set-up step again.
g "sudo lotus storage block --yes >/dev/null; sudo lotus arm --yes >/dev/null; t wait-auth $STICK1 0"
g "sudo systemctl stop lotus; sudo sh -c 'for f in /var/lib/lotus/secure/policy.dat*; do printf XXXX | dd of=\$f bs=1 seek=200 conv=notrunc 2>/dev/null; done'; sudo systemctl start lotus; sleep 2"
check "armed and damaged once more, LOTUS is locked down again" "sudo lotus status | grep -q 'LOCKED DOWN'"
reconfigured=$(g "sudo NEEDRESTART_SUSPEND=1 DEBIAN_FRONTEND=noninteractive dpkg-reconfigure lotus-usb" 2>&1)
reconfigured_status=$?
printf '%s\n' "$reconfigured" | sed 's/^/    /'
if [ "$reconfigured_status" = 0 ] && printf '%s' "$reconfigured" | grep -q 'was reset'; then ok "dpkg-reconfigure resets it too"; else bad "dpkg-reconfigure resets it too" "dpkg-reconfigure ended with $reconfigured_status"; fi
check "LOTUS is disarmed, and every device is on" "t json 'not d.armed and not d.lockdown' && t wait-auth $STICK1 1 && t wait-auth $STICK2 1 && t all-on"

# ---------------------------------------------------------------- removing

section "Removing with apt"
plug c1 usb-serial 5 chardev=nowhere always-plugged=on serial=$SERIAL
g "sudo lotus strict on >/dev/null; sudo lotus storage readonly >/dev/null; sudo lotus usb trusted --yes >/dev/null; sudo lotus arm --yes >/dev/null"
check "armed with a blocked adapter, read-only disks and shut controllers" "t wait-auth $SERIAL 0 && t wait-ro $STICK1 1 && t wait-ro $STICK2 1 && t wait-defaults 0"
apt remove -y lotus-usb
apt_said "apt removes the package" "Removing lotus-usb"
check "every device is on" "t wait-auth $SERIAL 1 && t all-on"
check "the controllers are open" "[ \"\$(t defaults)\" = '1 ' ]"
check "the disks are writable again" "t wait-ro $STICK1 0 && t wait-ro $STICK2 0 && b=\$(t block $STICK1) && sudo mount /dev/\$b /mnt && sudo touch /mnt/written-after-removal && sudo umount /mnt"
check "the program, the service, the read-only rule and the policy store are gone" "$nothing_left"
check "systemd no longer knows the service and no daemon runs" "! systemctl cat lotus >/dev/null 2>&1 && ! pidof lotus"
check "the activity log is all that is left" "[ \"\$(sudo ls -A /var/lib/lotus | tr '\n' ' ')\" = 'events.jsonl ' ]"
check "dpkg has the package as removed, with something left to purge" "dpkg-query -W -f='\${db:Status-Abbrev}' lotus-usb | grep -q '^rc'"

section "Installing again after a removal"
apt install -y ./lotus-usb-next.deb
apt_said "apt installs the package again, and LOTUS starts as new" "It is disarmed, so nothing is blocked yet"
check "the service is switched on and the daemon runs" "systemctl is-enabled --quiet lotus && systemctl is-active --quiet lotus"
check "the policy of before is not back: disarmed, everything allowed, nothing trusted" "t json 'not d.armed and d.storage == \"allow\" and d.usb == \"allow\" and not d.strict and d.trusted == 0'"
check "the activity log still has the removal" "sudo lotus log 1000 | grep -q 'LOTUS is being removed'"

section "Purging with apt, while LOTUS is locked down"
g "sudo lotus storage block --yes >/dev/null; sudo lotus arm --yes >/dev/null"
check "armed again, both sticks are off" "t wait-auth $STICK1 0 && t wait-auth $STICK2 0"
g "sudo systemctl stop lotus; sudo sh -c 'for f in /var/lib/lotus/secure/policy.dat*; do printf XXXX | dd of=\$f bs=1 seek=200 conv=notrunc 2>/dev/null; done'; sudo systemctl start lotus; sleep 2"
check "with its store damaged LOTUS is locked down, and the sticks stay off" "sudo lotus status | grep -q 'LOCKED DOWN' && t auth $STICK1 | grep -qx 0 && t auth $STICK2 | grep -qx 0"
apt purge -y lotus-usb
apt_said "apt purges the package" "Purging configuration files for lotus-usb"
check "every device is on" "t wait-auth $STICK1 1 && t wait-auth $STICK2 1 && t all-on"
check "nothing of LOTUS is left, the activity log included" "$nothing_left && ! sudo test -e /var/lib/lotus"
check "dpkg knows nothing of the package any more" "! dpkg-query -W lotus-usb 2>/dev/null"

section "Removing when the daemon cannot help"
apt install -y ./lotus-usb.deb
g "sudo lotus strict on >/dev/null; sudo lotus storage readonly >/dev/null; sudo lotus usb trusted --yes >/dev/null; sudo lotus arm --yes >/dev/null"
check "installed again and armed: the adapter is off, the sticks are read-only, the controllers are shut" "t wait-auth $SERIAL 0 && t wait-ro $STICK1 1 && t wait-ro $STICK2 1 && t wait-defaults 0"
g "sudo systemctl stop lotus; sudo rm /usr/bin/lotus"
apt purge -y lotus-usb
apt_said "with the daemon stopped and the program deleted, apt still purges the package" "Switching every USB device back on directly"
check "the package's own script switched every device on" "t wait-auth $SERIAL 1 && t all-on"
check "and made the disks writable again" "t wait-ro $STICK1 0 5 && t wait-ro $STICK2 0 5 && b=\$(t block $STICK1) && sudo mount /dev/\$b /mnt && sudo touch /mnt/written-after-purge && sudo umount /mnt"
check "and opened the controllers" "[ \"\$(t defaults)\" = '1 ' ]"
check "nothing of LOTUS is left" "$nothing_left && ! sudo test -e /var/lib/lotus && ! dpkg-query -W lotus-usb 2>/dev/null"

# ---------------------------------------------------------------- after the tar.gz

section "A computer where LOTUS was installed from the tar.gz archive"
g "cd release && sudo ./install.sh --no-trust >/dev/null 2>&1; sudo lotus storage block --yes >/dev/null; sudo lotus trust vendor 0403 >/dev/null; sudo lotus arm --yes >/dev/null"
check "LOTUS from the archive is installed and armed, and both sticks are off" "test -x /usr/local/bin/lotus && test -e /etc/systemd/system/lotus.service && t wait-auth $STICK1 0 && t wait-auth $STICK2 0"
apt install -y ./lotus-usb.deb
apt_said "apt installs the package on top, which says it replaces that copy" "replaces the copy that was installed from the tar.gz archive"
check "the program, the uninstaller and the service file of the archive are gone" "! test -e /usr/local/bin/lotus && ! test -e /usr/local/sbin/lotus-uninstall && ! test -e /etc/systemd/system/lotus.service"
check "the daemon runs from the package's program and service file" "systemctl is-active --quiet lotus && [ \"\$(sudo readlink /proc/\$(pidof lotus)/exe)\" = /usr/bin/lotus ] && [ \"\$(systemctl show -p FragmentPath --value lotus)\" = /usr/lib/systemd/system/lotus.service ]"
check "it starts with the computer, through the package's service file" "systemctl is-enabled --quiet lotus && [ \"\$(readlink -f /etc/systemd/system/multi-user.target.wants/lotus.service)\" = /usr/lib/systemd/system/lotus.service ]"
check "the command that is found first is the package's" "[ \"\$(sudo sh -c 'command -v lotus')\" = /usr/bin/lotus ]"
check "the policy is unchanged: armed, storage blocked, one trusted vendor" "t json 'd.armed and d.storage == \"block\" and d.trusted == 1'"
check "both sticks are still off" "t auth $STICK1 | grep -qx 0 && t auth $STICK2 | grep -qx 0"
refused=$(g "cd release && sudo ./install.sh --no-trust" 2>&1)
refused_status=$?
printf '%s\n' "$refused" | sed 's/^/    /'
if [ "$refused_status" != 0 ] && printf '%s' "$refused" | grep -q 'package lotus-usb'; then ok "install.sh from the archive refuses while the package is installed, and says why"; else bad "install.sh from the archive refuses while the package is installed, and says why"; fi
check "and has put nothing back into /usr/local" "! test -e /usr/local/bin/lotus && ! test -e /usr/local/sbin/lotus-uninstall && ! test -e /etc/systemd/system/lotus.service"

# The archive of LOTUS 1.7.0 and older does not refuse. What its install.sh
# does is done by hand here, and the next update of the package has to clear it away.
g "cd release && sudo install -m 0755 lotus /usr/local/bin/lotus && sudo install -m 0755 uninstall.sh /usr/local/sbin/lotus-uninstall && sudo install -m 0644 lotus.service /etc/systemd/system/lotus.service && sudo systemctl daemon-reload && sudo systemctl enable lotus.service >/dev/null 2>&1 && sudo systemctl restart lotus.service"
check "an older archive installed over the package: the daemon runs from /usr/local again" "sleep 2; [ \"\$(sudo readlink /proc/\$(pidof lotus)/exe)\" = /usr/local/bin/lotus ] && sudo lotus status | grep -q ARMED"
apt install -y ./lotus-usb-next.deb
apt_said "the update of the package says it replaces that copy" "replaces the copy that was installed from the tar.gz archive"
check "the files of the archive are gone again" "! test -e /usr/local/bin/lotus && ! test -e /usr/local/sbin/lotus-uninstall && ! test -e /etc/systemd/system/lotus.service"
check "the daemon runs from the package's program, starts with the computer, and the policy is unchanged" "systemctl is-active --quiet lotus && [ \"\$(sudo readlink /proc/\$(pidof lotus)/exe)\" = /usr/bin/lotus ] && systemctl is-enabled --quiet lotus && [ \"\$(readlink -f /etc/systemd/system/multi-user.target.wants/lotus.service)\" = /usr/lib/systemd/system/lotus.service ] && t json 'd.armed and d.storage == \"block\" and d.trusted == 1'"
check "both sticks are still off" "t auth $STICK1 | grep -qx 0 && t auth $STICK2 | grep -qx 0"
apt purge -y lotus-usb
apt_said "apt purges the package" "Purging configuration files for lotus-usb"
check "every device is on and nothing of LOTUS is left" "t wait-auth $STICK1 1 && t all-on && $nothing_left && ! sudo test -e /var/lib/lotus"

# ---------------------------------------------------------------- without systemd

section "Where systemd does not run"
# A container has systemd installed and not running. Here that is a view of
# this machine in which the folder systemd announces itself in is empty.
# A stick is switched off by hand first: it stands for a device that the host
# of a container keeps off, which a package inside must not touch.
check "a stick is switched off by hand" "echo 0 | sudo tee /sys/bus/usb/devices/\$(t name $STICK1)/authorized >/dev/null && t auth $STICK1 | grep -qx 0"
hidden="sudo unshare -m sh -c 'mount -t tmpfs tmpfs /run/systemd && exec \"\$@\"' sh"
output=$(g "$hidden dpkg -i lotus-usb.deb" 2>&1)
status=$?
printf '%s\n' "$output" | sed 's/^/    /'
if [ "$status" = 0 ] && printf '%s' "$output" | grep -q 'systemd is not running here'; then ok "the package installs without failing and says the daemon was not started"; else bad "the package installs without failing and says the daemon was not started" "dpkg ended with $status"; fi
check "no daemon was started" "! pidof lotus"
check "the service is set to start with the system all the same" "test -L /etc/systemd/system/multi-user.target.wants/lotus.service"
output=$(g "$hidden dpkg --purge lotus-usb" 2>&1)
status=$?
printf '%s\n' "$output" | sed 's/^/    /'
if [ "$status" = 0 ]; then ok "the package is purged there without failing"; else bad "the package is purged there without failing" "dpkg ended with $status"; fi
check "the stick that was off is still off: the kernel's switches were left alone" "t auth $STICK1 | grep -qx 0"
check "nothing of LOTUS is left" "$nothing_left && ! sudo test -e /var/lib/lotus"
g "echo 1 | sudo tee /sys/bus/usb/devices/\$(t name $STICK1)/authorized >/dev/null"

# A chroot: the same files, seen from a place with no /proc, no /sys and no /run.
g "sudo mkdir -p /mnt/root && sudo mount --bind / /mnt/root && sudo mount --bind /dev /mnt/root/dev"
output=$(g "sudo chroot /mnt/root dpkg -i /home/lotus/lotus-usb.deb" 2>&1)
status=$?
printf '%s\n' "$output" | sed 's/^/    /'
if [ "$status" = 0 ]; then ok "in a chroot the package installs without failing"; else bad "in a chroot the package installs without failing" "dpkg ended with $status"; fi
check "no daemon was started" "! pidof lotus"
output=$(g "sudo chroot /mnt/root dpkg --purge lotus-usb" 2>&1)
status=$?
printf '%s\n' "$output" | sed 's/^/    /'
if [ "$status" = 0 ]; then ok "and is purged without failing"; else bad "and is purged without failing" "dpkg ended with $status"; fi
g "sudo umount /mnt/root/dev; sudo umount /mnt/root"
check "nothing of LOTUS is left" "$nothing_left && ! sudo test -e /var/lib/lotus"

# An image builder says through policy-rc.d that packages must not start services.
g "printf '#!/bin/sh\nexit 101\n' | sudo tee /usr/sbin/policy-rc.d >/dev/null; sudo chmod 0755 /usr/sbin/policy-rc.d"
apt install -y ./lotus-usb.deb
apt_said "where the system forbids packages to start services, the package installs and says the daemon is not running" "its daemon is not running"
check "the daemon was not started, and the service is set to start with the system" "! systemctl is-active --quiet lotus && ! pidof lotus && systemctl is-enabled --quiet lotus"
g "sudo rm /usr/sbin/policy-rc.d"
check "started by hand, LOTUS runs and is disarmed" "sudo systemctl start lotus && sleep 2 && sudo lotus status | grep -q DISARMED"
apt purge -y lotus-usb
apt_said "apt purges the package" "Purging configuration files for lotus-usb"
check "nothing of LOTUS is left and every device is on" "$nothing_left && ! sudo test -e /var/lib/lotus && t all-on"

finish
