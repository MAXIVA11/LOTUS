# Changelog

What changed in each version of LOTUS, newest first. The [releases page](https://github.com/MAXIVA11/LOTUS/releases) has the downloads, their checksums and how each release was tested.

Version numbers follow [semantic versioning](https://semver.org): the last number is for fixes, the middle one for additions that keep everything working, the first for a change that needs something from you when you update.

## 1.8.0, not released yet

### Added

- A trust entry made from a connected device now records what the device looks like, as a fingerprint of its descriptors. A device that reports the vendor ID, product ID and serial number of a trusted device and looks different is no longer treated as that device. It is reported under the new event number 2103, `lookalike`, and the notifier shows it. Trusting the device again adds its look to the entry. Entries from earlier versions get their fingerprint the first time their device is seen.
- "Hold new devices while this PC is locked". A device that is plugged in while the screen is locked, or while nobody is signed in, is switched off and stays off until it is trusted or plugged in again with someone there. Trusted devices and devices that were connected before are not held. On Windows it is a box on the Control page. On Linux it is `lotus hold on` and a box in the interface.
- The policy as a file. Export writes the policy and the trusted list to a file that is encrypted with a passphrase, and import puts such a file in force after showing what it would do. On Windows the buttons are on the Trusted page, and `LotusGuard --export` and `--import` do the same for scripts. On Linux it is `lotus export` and `lotus import`. A file from one system works on the other.
- A Debian package for Debian and Ubuntu, `lotus-usb_<version>_amd64.deb`, next to the tar.gz archive. `sudo apt install ./lotus-usb_*_amd64.deb` installs it. A newer file updates it and keeps the policy, `apt remove` switches every blocked device back on before the program goes, and `apt purge` also deletes the activity log. On a computer with LOTUS from the archive it takes over and keeps the policy. [docs/linux.md](docs/linux.md#install) has the details. The package comes with `man lotus`.
- A winget manifest for the Windows installer in `packaging/winget`, and `packaging/winget/new-version.ps1`, which writes it for a release. LOTUS is not in the winget catalog yet.
- `tests/linux/deb-test.sh`, which installs, updates, removes and purges the package on a real kernel. The build runs it on every change.
- `LotusGuard --scan` lists each device's fingerprint, whether it says it is a keyboard or a mouse, and whether someone is at the screen. `lotus status --json` has the fields `holdWhileLocked` and `session`.

### Changed

- Pressing Trust on a device that an entry already names, and no longer covers, now adds what changed to the entry. Before, the entry had to be removed and made again.
- `install.sh` from the archive refuses to run on a computer where the package `lotus-usb` is installed.

### Fixed

- The safety net for keyboards and mice counted every working input device as something to type or click with. On a computer with a built-in light controller, or with a trusted headset that has buttons, it therefore never let a waiting keyboard in, and "Approve new" could lock someone out. Only a device that says it is a keyboard or a mouse counts now, and such a device is the first to be let in. Found while preparing the hardware test of the safety net.

## 1.7.0, 2026-11-28

### Added

- Keyboards and mice have a third choice, "Approve new". A new keyboard, mouse or other input device waits until you approve it, whatever the rule for other devices says. That stops a device that poses as a keyboard and types on its own. The ones connected when you switch it on are offered for trust in the same step. On Windows it is on the Control page. On Linux it is `lotus input approve` and the same choice in the interface.
- A safety net under that choice: if no keyboard and no mouse works at all for 15 seconds, one waiting input device is let in, marked as not approved and logged under the new event number 2102. It waits again once an approved one works. A laptop's own keyboard and a Bluetooth keyboard count as working.
- `LotusGuard --scan` lists the keyboards and mice that are not USB devices, and `lotus status --json` has the field `input`.

### Changed

- On Windows the choice for keyboards and mice replaces the box "Keep keyboards and mice working". "Always work" is what the ticked box was, and "Trusted only" is what the empty box was. The default is unchanged.
- An older version reading a policy with "Approve new" takes it for "Trusted only", which is the closest it has.

## 1.6.0, 2026-11-27

### Added

- Trust that ends by itself. A trust entry can carry an end, given as a length of time (`12h`, `7d`, `2w`) or a date. When the time is up the service takes the entry off the list, blocks the device if the policy says so, and writes it to the log as "trust ended". On Windows the field is on the Trusted page. On Linux it is `--for` and `--until` on `lotus trust`, and the key `e` in the interface.
- The Windows event log and the Linux journal get a copy of every line of the activity log. Each kind of event has a number that stays the same from version to version, so log collectors can filter on it. [docs/logging.md](docs/logging.md) has the table.
- `lotus status --json` on Linux prints the status as one JSON object for monitoring tools. `LotusGuard --scan` on Windows now includes the version and the time of the last tampering event.
- On Linux, a kernel started with `usbcore.authorized_default=2` holds back every device that is not built in until the daemon has looked at it. That closes the seconds before the daemon runs. LOTUS now takes such a system over correctly. [docs/linux.md](docs/linux.md) says how to set it and what to watch out for.
- `SECURITY.md`, with a private way to report a weakness.
- A fuzzer for the parsers in `tests/Lotus.Fuzz`. The build runs it on every change.
- The build attests the files it produces, so a download can be checked against the commit it was built from.

### Changed

- The end of a trust entry is understood from 1.6.0 on. An older version reading the same policy would take the entry for trust without an end, so do not install an older version over this one while such entries exist.

### Fixed

- A number too large to hold, such as `1e999`, was accepted in JSON on Linux and refused on Windows. It is refused on both. The fuzzer found this.
- A device name could come out of cleaning one character longer than the limit of 96. The fuzzer found this too.
- `lotus --socket` with a path too long for a socket ended with a crash report. It now says what is wrong.
- Linux: a device that was being unplugged could be taken for an unknown device for a moment, because the kernel removes its descriptors before its folder. Under "trusted only" that put a "could not block" warning in the log. The test in the virtual machine found this.

## 1.5.0, 2026-11-27

### Added

- An interactive interface for Linux. `sudo lotus` on its own at a terminal opens the five pages the Windows app has, driven with the keyboard.

### Changed

- At a terminal the plain commands use the colours of the interface.

## 1.4.0, 2026-11-27

### Added

- Trust by hand: a vendor ID, a vendor and product ID, or an instance path, for a device that need not be plugged in.
- A whole vendor as a kind of trust entry.
- Setup asks whether to trust the USB devices that are connected.

### Changed

- "Refuse new devices before they start" is off after installation. A new installation starts disarmed, with everything allowed and keyboards and mice kept working.

### Fixed

- The banner in the README was cut off in viewers that freeze a picture early.

## 1.3.0, 2026-11-27

### Added

- LOTUS for Linux: a daemon and the `lotus` command, with the rules, the decision engine and the encrypted store of the Windows version.

### Fixed

- Windows: drives are writable again without replugging after read-only mode is lifted by removal or by releasing everything.
- Windows: the setup window stood still when it was opened while the service was busy.

## 1.2.0, 2026-11-27

### Added

- Strict mode: a device the policy blocks, and that the PC has never seen, does not start at all.
- The policy, the trusted list and the list of blocked devices are encrypted and authenticated. Only the service can read them.

### Removed

- The LOTUS password. Changing the policy, updating and removing need administrator rights and nothing else.

### Changed

- `LotusGuard --release-all` disarms LOTUS as well, and works without the service.

## 1.1.0, 2026-11-27

### Added

- The policy moved into a store only the service can write. A changed or deleted store is put back and logged as tampering.
- The service cannot be stopped, reconfigured or deleted with the Windows tools.
- A trusted device is remembered with what it does. A device that comes back with a new function is no longer trusted.

### Fixed

- Four weaknesses a security review found in 1.0.0. [docs/security.md](docs/security.md) lists them.
- A blocked drive could stay usable for seconds while a program had it open.

## 1.0.0, 2026-11-26

The first release: removable storage set to allow, read-only or block, other USB devices set to allow or trusted only, a trusted list, an activity log and a notifier, for Windows 10 and 11.
