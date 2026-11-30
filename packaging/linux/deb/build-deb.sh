#!/bin/sh
# Packs the program that build-linux.sh published into a Debian package.
#
#   packaging/linux/deb/build-deb.sh <version> <program file> <package file>
#
# build-linux.sh calls it. It needs dpkg-deb and runs the program once, for
# the text of the manual page, so it has to run on Linux on a 64-bit Intel or
# AMD computer.
set -eu
umask 022

[ $# -eq 3 ] || { echo "Usage: build-deb.sh <version> <program file> <package file>" >&2; exit 2; }
version=$1
program=$2
package=$3
here=$(cd "$(dirname "$0")" && pwd)
top=$(cd "$here/../../.." && pwd)

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
root="$work/root"

# A build that sets SOURCE_DATE_EPOCH gets the same dates every time.
epoch=${SOURCE_DATE_EPOCH:-$(date +%s)}

# The package keeps to the places Debian gives a package. /usr/local and
# /etc/systemd/system, where install.sh puts things, belong to the
# administrator: dpkg deletes /usr/local/bin with the package if nothing else
# is in it.
install -d "$root/DEBIAN" "$root/usr/bin" "$root/usr/lib/systemd/system" \
    "$root/usr/share/doc/lotus-usb" "$root/usr/share/man/man8"
install -m 0755 "$program" "$root/usr/bin/lotus"

# One service file for both ways of installing. Only the path differs.
sed 's:^ExecStart=/usr/local/bin/lotus :ExecStart=/usr/bin/lotus :' "$top/packaging/linux/lotus.service" \
    > "$root/usr/lib/systemd/system/lotus.service"
grep -q '^ExecStart=/usr/bin/lotus daemon$' "$root/usr/lib/systemd/system/lotus.service" \
    || { echo "lotus.service no longer starts /usr/local/bin/lotus, so the path could not be changed." >&2; exit 1; }

# The manual page lists the commands as the program itself prints them, so it
# cannot fall behind. Roff reads a backslash and a hyphen in its own way.
"$program" help | tr -d '\r' | sed -n '/^  lotus /,$p' | sed -e 's/\\/\\e/g' -e 's/-/\\-/g' > "$work/commands"
[ -s "$work/commands" ] || { echo "\"$program help\" printed no list of commands." >&2; exit 1; }
sed -e "s/@VERSION@/$version/" -e "s/@DATE@/$(date -u -d "@$epoch" +%Y-%m-%d)/" \
    -e "/^@COMMANDS@\$/{r $work/commands" -e 'd' -e '}' "$here/lotus.8" \
    | gzip -9n > "$root/usr/share/man/man8/lotus.8.gz"

# A copy of the tree made on Windows can have Windows line ends in it.
tr -d '\r' < "$top/LICENSE" > "$work/LICENSE"
{
    cat <<EOF
Format: https://www.debian.org/doc/packaging-manuals/copyright-format/1.0/
Upstream-Name: LOTUS
Upstream-Contact: https://github.com/MAXIVA11/LOTUS/issues
Source: https://github.com/MAXIVA11/LOTUS
Comment: The program is one file that carries the .NET runtime it runs on.
 The .NET runtime is Copyright (c) .NET Foundation and Contributors and is
 under the same license. Its own notices are at
 https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT

Files: *
Copyright: $(sed -n 's/^Copyright (c) //p' "$work/LICENSE" | head -n 1)
License: Expat

License: Expat
EOF
    # The text of the license, the way this format wants it: every line
    # starts with a space and an empty line is a dot.
    sed -e '1,/^Copyright (c) /d' "$work/LICENSE" | sed -e '/./,$!d' -e 's/^$/./' -e 's/^/ /'
} > "$root/usr/share/doc/lotus-usb/copyright"

{
    cat <<EOF
lotus-usb ($version) stable; urgency=medium

  * LOTUS $version. What changed in this version and in the ones before it:
    https://github.com/MAXIVA11/LOTUS/blob/main/CHANGELOG.md

 -- MAXIVA11 <MAXIVA11@users.noreply.github.com>  $(LC_ALL=C date -u -R -d "@$epoch")
EOF
} | gzip -9n > "$root/usr/share/doc/lotus-usb/changelog.gz"

chmod 0644 "$root/usr/lib/systemd/system/lotus.service" "$root"/usr/share/doc/lotus-usb/* "$root/usr/share/man/man8/lotus.8.gz"

sed -e "s/@VERSION@/$version/" -e "s/@SIZE@/$(du -sk "$root/usr" | cut -f 1)/" "$here/control" > "$root/DEBIAN/control"
for script in preinst postinst prerm postrm; do
    install -m 0755 "$here/$script" "$root/DEBIAN/$script"
done
(cd "$root" && find usr -type f -exec md5sum {} + | sort -k 2) > "$root/DEBIAN/md5sums"

# xz is read by every dpkg. Ubuntu's own default, zstd, is not read by Debian 11 and older.
mkdir -p "$(dirname "$package")"
dpkg-deb -Zxz --root-owner-group --build "$root" "$package" >/dev/null
