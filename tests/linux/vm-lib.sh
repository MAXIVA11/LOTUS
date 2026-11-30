# The test machine and the helpers that vm-test.sh and deb-test.sh share.
# It is not run on its own. A test sets "here" to the folder of these scripts
# and "work" to the folder for the machine's files, and then reads this file.
#
# Needs: qemu-system-x86_64, qemu-img, cloud-localds, ssh, python3, curl,
# mkfs.ext4. With /dev/kvm a machine starts in under a minute. Without it
# QEMU emulates the processor and everything takes much longer.

cache=${LOTUS_VM_CACHE:-$HOME/.cache/lotus-vm}
image_url=${LOTUS_VM_IMAGE:-https://cloud-images.ubuntu.com/noble/current/noble-server-cloudimg-amd64.img}
port=${LOTUS_VM_PORT:-2222}
qmp="$work/qmp.sock"

passed=0
failed=0
failures=()

section() { printf '\n== %s\n' "$*"; }
ok() { passed=$((passed + 1)); printf '  PASS  %s\n' "$1"; }
bad() {
    failed=$((failed + 1))
    failures+=("$1")
    printf '  FAIL  %s\n' "$1"
    [ -n "${2:-}" ] && printf '%s\n' "$2" | sed 's/^/          /'
}

ssh_options=(-i "$work/key" -p "$port" -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null
    -o LogLevel=ERROR -o ConnectTimeout=5 -o BatchMode=yes)
scp_options=(-q -i "$work/key" -P "$port" -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null -o LogLevel=ERROR)

# Runs a command in the machine.
g() { ssh "${ssh_options[@]}" lotus@127.0.0.1 "$@"; }

# check "what is expected" command...   passes when the command in the machine succeeds.
check() {
    local what=$1 output
    shift
    if output=$(g "$@" 2>&1); then ok "$what"; else bad "$what" "$(printf '%s' "$output" | tail -n 6)"; fi
}

# check_not "what is expected" command...   passes when the command fails.
check_not() {
    local what=$1 output
    shift
    if output=$(g "$@" 2>&1); then bad "$what" "$(printf '%s' "$output" | tail -n 6)"; else ok "$what"; fi
}

plug() { python3 "$here/qmp.py" "$qmp" plug "$@" || bad "QEMU plugged in $1"; }
unplug() { python3 "$here/qmp.py" "$qmp" unplug "$1" || bad "QEMU pulled out $1"; }

lotus_log() { g "sudo lotus log 400" 2>/dev/null; }

stop_machine() {
    if [ -f "$work/qemu.pid" ]; then
        kill "$(cat "$work/qemu.pid")" 2>/dev/null
        rm -f "$work/qemu.pid"
    fi
}
trap stop_machine EXIT

wait_for_ssh() {
    local tries=0
    while [ "$tries" -lt "${1:-180}" ]; do
        g true 2>/dev/null && return 0
        tries=$((tries + 1))
        sleep 2
    done
    return 1
}

# Gets everything ready that a machine is started from: the Ubuntu image, a
# disk on top of it, a key to log in with and three small disks to plug in as
# USB sticks.
prepare_machine() {
    local tool n
    for tool in qemu-system-x86_64 qemu-img cloud-localds ssh ssh-keygen python3 curl mkfs.ext4; do
        command -v "$tool" >/dev/null 2>&1 || { echo "Missing: $tool"; exit 2; }
    done

    mkdir -p "$cache"
    image="$cache/$(basename "$image_url")"
    if [ ! -s "$image" ]; then
        echo "  Downloading $(basename "$image_url")"
        curl -fL --retry 3 -o "$image.part" "$image_url" || { echo "Could not download the image."; exit 2; }
        mv "$image.part" "$image"
    fi

    rm -f "$work/disk.qcow2" "$work/key" "$work/key.pub" "$qmp"
    qemu-img create -q -f qcow2 -F qcow2 -b "$image" "$work/disk.qcow2" 8G
    ssh-keygen -q -t ed25519 -N '' -f "$work/key"
    cat > "$work/user-data" <<EOF
#cloud-config
users:
  - name: lotus
    sudo: ALL=(ALL) NOPASSWD:ALL
    shell: /bin/bash
    ssh_authorized_keys:
      - $(cat "$work/key.pub")
ssh_pwauth: false
EOF
    printf 'instance-id: lotus-test\nlocal-hostname: lotus-test\n' > "$work/meta-data"
    cloud-localds "$work/seed.img" "$work/user-data" "$work/meta-data"

    mkdir -p "$work/phone"
    echo "a file on the pretend phone" > "$work/phone/photo.txt"

    # Each stick has a filesystem on it.
    for n in 1 2 3; do
        truncate -s 64M "$work/stick$n.img"
        mkfs.ext4 -q -F "$work/stick$n.img"
    done

    accel="tcg"
    cpu="max"
    if [ -e /dev/kvm ]; then
        [ -w /dev/kvm ] || sudo chmod 666 /dev/kvm 2>/dev/null
        if [ -w /dev/kvm ]; then accel="kvm"; cpu="host"; fi
    fi
    echo "  Processor: $accel"
}

# Starts the machine from its ordinary disk, with an empty USB controller that
# the test plugs devices into, and waits until it can be reached.
start_machine() {
    qemu-system-x86_64 -name lotus-test -machine "q35,accel=$accel" -cpu "$cpu" -smp 2 -m 2048 \
        -display none -serial "file:$work/console.log" \
        -drive "if=virtio,format=qcow2,file=$work/disk.qcow2" \
        -drive "if=virtio,format=raw,file=$work/seed.img" \
        -netdev "user,id=net0,hostfwd=tcp:127.0.0.1:$port-:22" -device virtio-net-pci,netdev=net0 \
        -device qemu-xhci,id=xhci,p2=12,p3=4 \
        -blockdev "driver=file,filename=$work/stick1.img,node-name=file1" -blockdev driver=raw,file=file1,node-name=disk1 \
        -blockdev "driver=file,filename=$work/stick2.img,node-name=file2" -blockdev driver=raw,file=file2,node-name=disk2 \
        -blockdev "driver=file,filename=$work/stick3.img,node-name=file3" -blockdev driver=raw,file=file3,node-name=disk3 \
        -chardev null,id=nowhere -netdev user,id=net1 -audiodev none,id=silence \
        -qmp "unix:$qmp,server=on,wait=off" -pidfile "$work/qemu.pid" -daemonize \
        || { echo "QEMU did not start."; exit 2; }

    if ! wait_for_ssh 240; then
        echo "The machine did not come up. The end of its console:"
        tail -n 40 "$work/console.log"
        exit 2
    fi
    g "cloud-init status --wait >/dev/null 2>&1; uname -r; . /etc/os-release; echo \$PRETTY_NAME"
}

# The kernel in a cloud image comes without the drivers for USB sticks unless the extra modules are there.
load_usb_storage() {
    if ! g "sudo modprobe usb-storage 2>/dev/null"; then
        echo "  Installing the kernel's extra modules for usb-storage"
        g "sudo apt-get update -qq >/dev/null 2>&1; sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq linux-modules-extra-\$(uname -r) >/dev/null 2>&1; sudo modprobe usb-storage" \
            || echo "  usb-storage is not available. The checks on disks will fail."
    fi
}

# Prints the count and ends the test: 0 when every check passed.
finish() {
    section "Result"
    printf '  %d passed, %d failed\n' "$passed" "$failed"
    if [ "$failed" -gt 0 ]; then
        printf '  Failed:\n'
        for name in "${failures[@]}"; do printf '    %s\n' "$name"; done
        exit 1
    fi
    exit 0
}
