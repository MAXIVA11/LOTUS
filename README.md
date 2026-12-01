<p align="center">
  <img src="docs/assets/banner.svg" width="100%" alt="LOTUS. Local Operational Trusted USB System. Offline device control for Windows and Linux.">
</p>

<p align="center">
  <a href="https://github.com/MAXIVA11/LOTUS/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/MAXIVA11/LOTUS/build.yml?branch=main&style=flat-square&label=build&labelColor=08080C&color=3DFF8B" alt="Build status"></a>
  <a href="https://github.com/MAXIVA11/LOTUS/releases/latest"><img src="https://img.shields.io/github/v/release/MAXIVA11/LOTUS?style=flat-square&label=release&labelColor=08080C&color=00F0FF" alt="Latest release"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-FF2D95?style=flat-square&labelColor=08080C" alt="MIT license"></a>
</p>

<p align="center">
  <a href="#install">Install</a> ·
  <a href="#linux">Linux</a> ·
  <a href="#your-first-policy">First policy</a> ·
  <a href="#how-blocking-works">How it works</a> ·
  <a href="#limits">Limits</a> ·
  <a href="#protection">Protection</a> ·
  <a href="#build-from-source">Build</a>
</p>

LOTUS decides which USB devices are allowed to work on a computer. On Windows you pick a policy in the app and a Windows service enforces it. On Linux a daemon enforces it and you set the policy with the `lotus` command.

It controls two things: removable storage, and every other plug and play (PnP) device on a USB port.

Most of this page describes the Windows version. [Linux](#linux) has a section of its own.

<p align="center">
  <img src="docs/images/demo.gif" width="100%" alt="A walkthrough of the LOTUS app in seven steps: it starts disarmed, you choose the rules and turn the master switch on, Apply lists what would be switched off, the status changes to armed, the device list shows three blocked devices, the trusted list shows one device, and the activity log lists each block.">
</p>

<img src="docs/assets/divider.svg" width="100%" alt="">

## What you can set

| Setting | Choices | What it covers |
| --- | --- | --- |
| Removable storage | Allow, Read-only, Block | USB drives, external disks, card readers, phones and cameras |
| PnP devices | Allow, Trusted only | Keyboards, mice, headsets, network and Bluetooth adapters, printers, hubs and anything else on USB |
| Keyboards and mice | Always work, Approve new, Trusted only | Every device that can act as a keyboard or mouse, under either choice for PnP devices |
| While the PC is locked | Off, Hold new devices | Every device that is plugged in while the screen is locked or nobody is signed in |
| Trusted list | One device, a whole model or a whole vendor | Devices on the list are never blocked |

A device you trust as "this device" is matched by its serial number. A device you trust as "whole model" is matched by vendor and product ID, so every unit of that model works. A "whole vendor" entry is matched by the vendor ID alone and covers everything that vendor makes.

When you trust a device that is plugged in, LOTUS also remembers what the device looks like beyond those numbers. A device that reports the same vendor ID, product ID and serial number and looks different is not treated as the trusted one. See [A device that copies a trusted one](#a-device-that-copies-a-trusted-one).

A new installation starts like this: disarmed, removable storage on Allow, PnP devices on Allow, keyboards and mice on Always work, "Refuse new devices before they start" and "Hold new devices while this PC is locked" not ticked, and an empty trusted list.

- Setup blocks nothing. LOTUS stays disarmed until you choose a policy and switch it on.
- Before a policy is applied, LOTUS lists the connected devices it would switch off.
- A blocked device stays off after it is replugged, after a restart, and while the service is stopped.
- With "Refuse new devices before they start" ticked, a blocked device this PC has never seen does not start at all: Windows itself refuses to install it.
- The policy and the trusted list sit in an encrypted store that only the LOTUS service can open. Someone who finds the files cannot read them, and a changed file is put back.
- An activity log records every block and release, and a small notifier next to the clock tells whoever is at the PC why the thing they just plugged in does nothing.
- Every line of that log also goes to the Windows event log, or to the journal on Linux, with an event number that stays the same from version to version. [docs/logging.md](docs/logging.md) has the table.

<img src="docs/assets/divider.svg" width="100%" alt="">

## Install

1. Download `LOTUS-Setup.exe` from the [releases page](https://github.com/MAXIVA11/LOTUS/releases), or build it yourself (see [Build from source](#build-from-source)).
2. Run it and accept the Windows administrator prompt.
3. Tick "Trust the USB devices that are connected right now" if you want your own devices on the trusted list from the start. It is not ticked unless you tick it.
4. Press <kbd>Install</kbd>, then <kbd>Open LOTUS</kbd>.

> [!NOTE]
> Nothing is blocked after installation. LOTUS stays disarmed until you choose a policy and switch it on.

The setup file is not code signed, so Windows SmartScreen may show "Windows protected your PC" the first time. Choose More info, then Run anyway. Each release lists the file's SHA-256 hash so you can check your download.

LOTUS runs on Windows 10 (version 1607 or newer) and Windows 11. It uses the .NET Framework 4.6.2 or newer that those versions already include, so there is no runtime to install.

<p align="center">
  <img src="docs/images/setup.png" width="62%" alt="The setup window">
</p>

## Linux

LOTUS for Linux has the same rules, the same decision engine and the same encrypted store. A daemon enforces the policy, and you set it in a terminal.

Download `lotus-<version>-linux-x64.tar.gz` from the [releases page](https://github.com/MAXIVA11/LOTUS/releases).

```sh
tar -xzf lotus-*-linux-x64.tar.gz
cd lotus-*-linux-x64
sudo ./install.sh
```

On Debian and Ubuntu there is a package as well. Download `lotus-usb_<version>_amd64.deb` from the same page.

```sh
sudo apt install ./lotus-usb_*_amd64.deb
```

It holds the same program. `sudo apt remove lotus-usb` takes it away again.

```sh
sudo lotus
```

<p align="center">
  <img src="docs/images/linux-control.png" width="100%" alt="The terminal interface of LOTUS on Linux, showing the Control page: the status ARMED, the master switch, the two rules, the Apply button and the latest activity.">
</p>

`sudo lotus` opens an interactive interface in the terminal with the same five pages as the Windows app, driven with the keyboard. Every setting is also a command, for scripts:

```sh
sudo lotus devices
sudo lotus storage block
sudo lotus arm
```

It needs a 64-bit Intel or AMD computer and a Linux that uses systemd. The program is one file that carries its own runtime.

To block a device, LOTUS uses the switch the kernel has for every USB device, the `authorized` file. A device that is switched off there has no driver and none of its functions. With strict mode switched on (`lotus strict on`), the kernel does not switch on anything that is plugged in until LOTUS has looked at it, so a device the policy blocks never runs.

> [!NOTE]
> The Linux version is tested on Ubuntu 24.04 in a virtual machine, with USB devices that QEMU emulates. The kernel in that test is real and the devices are not. It has not been run against physical USB hardware.

[docs/linux.md](docs/linux.md) has the commands, how blocking works on Linux, the limits and how it is tested.

There is no macOS version. Blocking a USB device on macOS takes entitlements that Apple grants to signed drivers and security products, and this project has no Mac to test on.

## Your first policy

1. Open LOTUS. The status reads DISARMED.
2. Under Removable storage, choose Allow, Read-only or Block.
3. Under PnP devices, choose Allow or Trusted only.
4. Turn the master switch on and press <kbd>Apply</kbd>.

Before anything changes, LOTUS shows which connected devices the new policy would switch off. If you chose Trusted only, it offers to put the devices that are connected right now on the trusted list, so your own headset and adapters keep working.

<p align="center">
  <img src="docs/images/apply.png" width="100%" alt="The confirmation shown before a policy is applied">
</p>

To let a blocked device in later, plug it in, open the Devices page and press <kbd>Trust device</kbd> or <kbd>Trust model</kbd>. It starts working within a second or two.

A device that is not plugged in can be trusted by hand on the Trusted page. Choose what you have and type it in:

| Kind | What to type | What it covers |
| --- | --- | --- |
| Vendor | The vendor ID, for example `046D` | Every device that vendor makes |
| Model | Vendor and product ID, for example `046D:C52B` | Every unit of that model |
| Device | The instance path, for example `USB\VID_0781&PID_5567\4C530001230505116353` | That one device |

Device Manager shows these under Details, as "Hardware Ids" and "Device instance path". An entry made by hand covers the device whatever it does, because LOTUS has not seen it. A whole vendor is a wide door: it also lets in devices you have never seen.

Trust can end by itself. Every entry on the Trusted page has a field for its end. Type how long the trust should last, such as `12h`, `7d` or `2w`, or a date such as `2026-12-04` or `2026-12-04 17:00`, and press <kbd>Enter</kbd>. When the time is up, LOTUS takes the entry off the list, blocks the device if the policy says so, and writes "trust ended" to the log. Clear the field for trust without an end.

<p align="center">
  <img src="docs/images/devices.png" width="100%" alt="The device list, with three blocked devices at the top">
</p>

Whoever is at the PC sees this when a device is blocked:

<p align="center">
  <img src="docs/images/toast.png" width="412" alt="The notification shown when a device is blocked">
</p>

### Keyboards and mice

A device can pose as a keyboard and type commands on its own the moment it is plugged in. Keyboards and mice therefore have a rule of their own, with three choices:

| Choice | What happens |
| --- | --- |
| Always work | Any keyboard or mouse works, even under Trusted only, so you can always reach LOTUS. A device that types on its own gets in too. This is how LOTUS starts |
| Approve new | A new keyboard, mouse or other input device waits until you approve it, whatever PnP devices is set to. The ones on the trusted list work |
| Trusted only | Keyboards and mice are treated like every other device, with no exception. Only has an effect when PnP devices is set to Trusted only |

When you switch to Approve new, LOTUS offers to put the keyboards and mice that are connected right now on the trusted list, so yours keep working. A new one shows up on the Devices page as WAITING. Press <kbd>Trust device</kbd> there to approve it.

Approve new covers every device with an input function, also a headset with buttons or a stick that is a keyboard as well, because any of them can type. A device built into the computer does not wait.

Approve new cannot lock you out for good. If no keyboard and no mouse works at all, LOTUS waits 15 seconds and then lets one waiting input device in. It is marked NOT APPROVED, the activity log says so, and it waits again as soon as an approved keyboard or mouse works. A laptop's own keyboard and a keyboard on Bluetooth count as working, so on a laptop nothing is let in this way. A headset with buttons or a light controller does not count, because nobody can type or click with it.

> [!WARNING]
> Choose Trusted only for keyboards and mice only on a computer where nobody should ever plug in a new one, and trust your own keyboard and mouse first. It has no safety net. If it goes wrong, see [If you lock yourself out](#if-you-lock-yourself-out).

### A device that copies a trusted one

Vendor ID, product ID and serial number are the three values that keystroke injection tools let their user type in. A stick that is set to the IDs of your keyboard would pass for your keyboard if those were all LOTUS compared.

LOTUS therefore keeps a fingerprint with every trust entry it makes from a connected device. The fingerprint is made from the rest of what the device reports about itself: the version of the product, which text fields it has, which kinds of function it has, and for a keyboard, mouse or other input device how that function is built. A device that shows up with the IDs of a trust entry and another fingerprint is not covered by that entry.

- Under Approve new or Trusted only such a device is switched off like any device nobody trusted.
- The Devices page says that it reports the name and number of a trusted device and looks different.
- The activity log gets a line of the kind "lookalike", with an event number of its own, and the notifier shows it.

A real device can change its look as well: after a firmware update, or when a second unit of a model comes from a later production run. Press <kbd>Trust device</kbd> or <kbd>Trust model</kbd> on it again, and the entry keeps both looks.

An entry made by an earlier version of LOTUS gets its fingerprint the first time its device is seen after the update. An entry typed in by hand and an entry for a whole vendor have none.

### While the PC is locked

Windows installs and starts a USB device that is plugged in while the screen is locked. A device that poses as a network adapter gets a network connection on a locked PC, and published attacks have used that to collect credentials. A device that poses as a keyboard can wait until you are back.

With "Hold new devices while this PC is locked" ticked, a device that is plugged in while the screen is locked, or while nobody is signed in, is switched off. It stays off after you unlock. To let it work, trust it, or unplug it and plug it in again while you are at the PC. The Devices page shows it as WAITING.

- A device on the trusted list is not held.
- What was connected before the screen was locked is not held, also when Windows reports it again after sleep.
- A session over Remote Desktop does not count as someone being at the PC.
- If the PC has no working keyboard or mouse at all for 15 seconds, one waiting keyboard or mouse is let in and marked NOT APPROVED, as under Approve new, so that you can type your password.

### The policy as a file

On the Trusted page, <kbd>Export</kbd> writes the policy and the trusted list to one file, and <kbd>Import</kbd> puts such a file in force. Use it to set up a second computer the same way, or keep the file as a copy.

<p align="center">
  <img src="docs/images/export.png" width="100%" alt="The export dialog on the Trusted page: a field for the passphrase, a second field for the same passphrase again, and the buttons Cancel and Export.">
</p>

The file is encrypted with a passphrase you choose when you export, at least 8 characters long. LOTUS does not keep the passphrase, and the file cannot be opened without it. A file that was changed after LOTUS wrote it is refused.

Before an import changes anything, LOTUS lists what it would do on this computer and which connected devices it would switch off. The keyboards and mice that work right now are put on the trusted list unless you untick that, because a policy from another computer knows nothing about the keyboard on this one. You can also take the trusted list alone and leave the switches as they are.

An entry for a device without a serial number names a USB port of the computer it was made on. It comes along in the file and matches nothing on another computer.

For scripts, `LotusGuard.exe --export <file>` and `LotusGuard.exe --import <file>` do the same from an administrator command prompt, and `lotus export` and `lotus import` on Linux. The file is the same on both systems.

<img src="docs/assets/divider.svg" width="100%" alt="">

## How blocking works

LOTUS Guard is a Windows service that runs as SYSTEM. Windows tells it as soon as a device appears on a USB port. The service reads what the device is from the device's own descriptors, checks that against the policy, and switches a blocked device off with the same Windows call Device Manager uses for "Disable device".

<p align="center">
  <img src="docs/assets/decision-flow.svg" width="100%" alt="A device on a USB port passes five checks from left to right. If LOTUS is disarmed, if Windows boots from the device, or if the device is on the trusted list, it is allowed. If it has storage and storage is set to block, or if it does anything else and USB devices are set to trusted only, it is blocked. A device that no check stops is allowed.">
</p>

Check 05 has two exceptions. A device that Windows reports as built into the computer, such as a laptop webcam, is allowed. So is a device whose only other function is input, as long as keyboards and mice are set to Always work.

With keyboards and mice set to Approve new, there is one more check in front of check 05: a device that can act as a keyboard or mouse, and is not built in, waits for approval.

The disabled state belongs to that device, and Windows remembers it. A blocked drive stays off when it is unplugged and plugged back in, after a restart, and while the service is stopped. Devices this PC has seen before, and that the policy blocks, are marked as disabled while they are unplugged, so they are already off when they come back.

A device this PC has never seen has no record to mark. For those, LOTUS uses the device installation restrictions that are part of Windows: while LOTUS is armed, Windows refuses to install any USB device the policy blocks, so such a device never starts. This is the "Refuse new devices before they start" switch. It is off after installation, and you tick it on the Control page. A new device the policy allows, such as a new keyboard, is let through by LOTUS and works a fraction of a second later.

Sometimes Windows refuses to stop a device because a program has it open, typically Explorer reading a drive that was just plugged in. LOTUS then takes the device off the bus by resetting its USB port, which no program can refuse.

LOTUS keeps a ledger of every device it switched off and only ever re-enables devices on that ledger. A device you disabled yourself in Device Manager stays disabled.

A trusted device is remembered together with what it does. If a trusted headset comes back presenting a keyboard or a disk as well, it is no longer treated as trusted. It is also remembered by what it looks like, so a device that copies its vendor ID, product ID and serial number and nothing else is not treated as trusted either.

Read-only mode works differently. It sets the "Removable Storage Access" policy that is built into Windows, so the storage stack itself refuses the write. LOTUS restarts connected drives for a moment so the change reaches them.

The full description is in [docs/how-it-works.md](docs/how-it-works.md).

## Limits

- Trust is based on what a device reports about itself. LOTUS compares more of that than the vendor ID, product ID and serial number, but a device built to copy everything a trusted device reports, down to the version of the product and the build of its input functions, is treated as that device.
- The fingerprint leaves out what depends on the port a device is in. For a device that is not an input device it therefore holds little beyond the version of the product and the kinds of function. If a trusted device still shows up as changed in another port, trusting it again there adds the second look to its entry.
- Windows does not always let LOTUS read a device's descriptors back. A device whose descriptors could not be read is judged by vendor ID, product ID, serial number and functions alone.
- An entry from an earlier version gets its fingerprint from whatever device carries its IDs when LOTUS first sees it after the update.
- With keyboards and mice set to Always work, which is how LOTUS starts, any device that is only a keyboard or mouse works, including one that types on its own. Approve new stops that.
- Under Approve new, a computer that has no working keyboard or mouse at all lets one waiting input device in after 15 seconds. On a computer that normally runs without any, such as a server or a kiosk, that is the first one anyone plugs in. Use Trusted only there.
- When LOTUS puts your connected keyboard on the trusted list for you and the keyboard has no serial number, it trusts the model, because such a keyboard has a different identity in every port. Every unit of that model that looks the same is then treated as that keyboard.
- "Hold new devices while this PC is locked" covers devices that arrive while the screen is locked or nobody is signed in. A device that is plugged in while you are at the PC is not held, whatever it does later. On a computer nobody signs in to, such as a server, every new device waits until it is trusted.
- A device that is held runs for a few milliseconds before LOTUS has it switched off, like any blocked device this PC has never seen.
- A policy file is as safe as its passphrase. Someone who has the file and can guess the passphrase can read the policy and the trusted list.
- With "Refuse new devices before they start" off, which is how LOTUS starts, or on a Windows older than Windows 10 21H2, a blocked device this PC has never seen runs for a few milliseconds before LOTUS has it switched off.
- A trust entry for a whole vendor, or one typed in by hand, is not tied to what the device does. Any device that reports that vendor, model or path is let in.
- Windows reads the descriptors of every device that is plugged in, blocked or not. A device built to attack the Windows USB drivers through its descriptors is not stopped by LOTUS.
- If the PC already has device installation restrictions from an administrator or from Group Policy, LOTUS leaves them alone and does not add its own.
- LOTUS has no password. Anyone who can run the app as an administrator can change the policy, and an administrator who is determined to remove LOTUS, for example from Safe Mode, can do so.
- LOTUS covers USB ports. It does not manage Bluetooth pairing, Thunderbolt docks, SATA ports or network shares.
- Read-only mode applies to every removable drive, trusted ones included, because Windows applies it to the whole class of device. It also covers CD and DVD writers.
- The disk Windows boots from is never blocked, even when it is a USB disk.

## Protection

The policy and the trusted list are kept in an encrypted store, `C:\ProgramData\LOTUS\secure\policy.dat`. It is a binary file encrypted with AES-256 and authenticated with HMAC-SHA256. The key is random, tied to this PC, and readable by the service account only.

- Nobody else can read the store, administrators included. The app asks LOTUS Guard for the policy and sends each change to it.
- If someone edits, replaces or deletes the store, LOTUS Guard puts its own copy back and writes a "tampering" line to the activity log.
- The service cannot be stopped, reconfigured or deleted with the Windows tools. If its process is killed, Windows starts it again after a second, and blocked devices stay blocked in the meantime.
- If the store is wrecked while the service is not running, LOTUS locks down: it blocks removable storage and untrusted devices until setup is run again.

[docs/security.md](docs/security.md) has the details, the results of the security review of 1.0, and what LOTUS cannot protect against. If you find a weakness, [SECURITY.md](SECURITY.md) says how to report it in private.

## Try it without installing

`LOTUS.exe --demo` opens the app with simulated devices and a simulated guard. Nothing on the PC is changed, and you can plug a pretend flash drive in and out to see blocking and the notification.

## If you lock yourself out

With keyboards and mice set to Trusted only, an untrusted keyboard or mouse is blocked like any other device, and nothing lets one in. If you end up with no working input device:

1. Start Windows in Safe Mode. LOTUS Guard does not run there.
2. Use a keyboard LOTUS has not blocked. For most keyboards a different USB port is enough, because a keyboard without a serial number counts as a new device in each port.
3. Open an administrator command prompt and run `"C:\Program Files\LOTUS\LotusGuard.exe" --release-all`. It disarms LOTUS and switches every blocked device back on.
4. Restart, open LOTUS and fix the policy before you arm it again.

## Uninstall

Use "Installed apps" in Windows Settings, or run `"C:\Program Files\LOTUS\Uninstall.exe"`. The uninstaller switches every blocked device back on, lifts read-only mode, takes away the restrictions it set in Windows, and removes the service, the program files, the policy and the log.

<img src="docs/assets/divider.svg" width="100%" alt="">

## Build from source

For the Windows version you need Windows and the .NET SDK 8 or newer.

```powershell
git clone https://github.com/MAXIVA11/LOTUS.git
```

```powershell
powershell -ExecutionPolicy Bypass -File LOTUS\build.ps1
```

The result is `dist\LOTUS-Setup.exe`. The script builds the app and the service, runs the unit tests, packs both into the setup program and prints its SHA-256 hash.

The Linux version is built on Linux with `./build-linux.sh`, which writes `dist/lotus-<version>-linux-x64.tar.gz` and, where `dpkg-deb` is installed, `dist/lotus-usb_<version>_amd64.deb`.

| Folder | Contents |
| --- | --- |
| `src/Lotus.Core` | Policy model, the decision engine, the service loop and the encrypted store, which every version shares, and the Windows device calls |
| `src/Lotus.Guard` | `LotusGuard.exe`, the Windows service |
| `src/Lotus.App` | `LOTUS.exe`, the app and the notifier |
| `src/Lotus.Setup` | `LOTUS-Setup.exe`, the installer and uninstaller |
| `src/Lotus.Linux` | `lotus`, the Linux daemon and command |
| `packaging/linux` | The systemd service, the install and uninstall scripts, and the Debian package |
| `packaging/winget` | The manifest for the Windows Package Manager and the script that writes it for a release |
| `tests/Lotus.Tests` | Unit tests for the engine, the enforcement loop, the encrypted store, strict mode and the control pipe |
| `tests/Lotus.Linux.Tests` | The same tests against the Linux build, and tests for the Linux parts |
| `tests/Lotus.Fuzz` | A fuzzer that feeds the parsers broken input and checks what must hold whatever comes in |
| `tests/Lotus.Probe` | A small developer tool that runs single device calls, used by the hardware scripts |
| `tests/hardware` | Scripts that test device control and a full install on real Windows hardware |
| `tests/linux` | Scripts that test a full install, and the life of the Debian package, on a real Linux kernel in a virtual machine |

## Tests

`dotnet test tests\Lotus.Tests` runs the unit tests. They cover the policy engine, the encrypted store and strict mode, and they run the real service loop against a simulated USB bus and talk to it over a real pipe.

The scripts in `tests\hardware` need an administrator prompt and real devices. `e2e-install.ps1` updates whatever LOTUS is installed, also from 1.0 and 1.1, installs fresh, and then checks on real hardware that one chosen device is blocked and released, that Windows refuses a blocked device it has never seen and lets an allowed one in, that a blocked device stays off when it is plugged in again, that nothing in the store can be read, that the service resists being stopped, and that a changed policy store is put back. It also locks the screen once to check that a device arriving then is held, checks that a device with the IDs of a trusted one and another look waits, writes the policy to a file and reads it back, and leaves the PC without a trusted keyboard or mouse for about twenty seconds to check that one is let in. It ends by removing LOTUS and checking that nothing is left. `probe-hold.ps1` checks the lock screen rule alone, on the LOTUS that is installed, in about two minutes. Read the comments at the top of each script before running it.

`dotnet test tests/Lotus.Linux.Tests` runs the shared tests against the Linux build, together with tests for the Linux parts on a made-up device tree. `tests/linux/vm-test.sh` boots Ubuntu under QEMU, installs LOTUS and plugs emulated USB devices in and out. `tests/linux/deb-test.sh` installs, updates, removes and purges the Debian package in the same kind of machine. [docs/linux.md](docs/linux.md#how-it-is-tested) lists what they check.

`dotnet run -c Release --project tests/Lotus.Fuzz -- --seconds 60` feeds broken input to the places where LOTUS reads bytes it did not write: JSON, the policy, the files of the store, and what a USB device says about itself. That includes the policy file and the bytes the fingerprint is made from. It starts from valid samples and changes them at random. It is not guided by code coverage. The build runs it for two minutes on every change.

Every file the build produces is attested. With the GitHub command line tool, `gh attestation verify LOTUS-Setup.exe --repo MAXIVA11/LOTUS` checks that a download was built by this repository's workflow and from which commit. That holds for releases after 1.5.0.

[CHANGELOG.md](CHANGELOG.md) lists what changed in each version.

## Disclaimer

LOTUS is provided as it is, without warranty of any kind. It switches devices off, and a policy that is set wrongly can leave you without a working keyboard, mouse or disk. The authors are not responsible for damage, lost data, lost access or any other harm that comes from installing or using it. Try a policy on a computer you can afford to lose access to before you rely on it, and read [If you lock yourself out](#if-you-lock-yourself-out) first.

## License

MIT. See [LICENSE](LICENSE).
