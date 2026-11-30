using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace Lotus.Core
{
    /// <summary>
    /// What a device looks like beyond its name and number. Vendor ID, product
    /// ID and serial number are the three things every attack tool lets its
    /// user type in. The rest of what a device reports about itself, which
    /// version of the product it is and how its input functions are built,
    /// takes descriptors written for the purpose to copy. LOTUS boils that rest
    /// down to one short value and remembers it with a trust entry.
    ///
    /// Only what stays the same in every port goes in. A device that can run
    /// at more than one speed, such as a USB 3 drive, describes itself
    /// differently on a fast port than on a slow one: other packet sizes,
    /// other names for its configuration, sometimes another way of talking to
    /// its disk. None of that may count, or a trusted drive would look like a
    /// stranger in the next port. So for most functions only their kind goes
    /// in. Input functions go in with their details, because keyboards and
    /// mice run at one speed and are the devices worth copying.
    /// </summary>
    public static class UsbFingerprint
    {
        /// <summary>
        /// Says how the value was made. A later version of LOTUS that makes it
        /// differently uses another prefix, and values with a prefix a version
        /// does not know are not compared.
        /// </summary>
        public const string Prefix = "A1-";

        private const byte TypeConfiguration = 2;
        private const byte TypeInterface = 4;
        private const byte TypeEndpoint = 5;
        private const byte TypeHid = 0x21;
        private const byte ClassHid = 3;

        /// <summary>
        /// The fingerprint for a device descriptor and the configuration
        /// descriptors that follow it, the way Linux keeps them in one file.
        /// Empty when the bytes do not start with a device descriptor.
        /// </summary>
        public static string FromBlob(byte[] descriptors)
        {
            if (descriptors == null || descriptors.Length < 18 || descriptors[0] < 18 || descriptors[1] != 1) return "";
            var device = new byte[18];
            Buffer.BlockCopy(descriptors, 0, device, 0, 18);

            var configurations = new List<byte[]>();
            int offset = descriptors[0];
            while (offset + 4 <= descriptors.Length)
            {
                int length = descriptors[offset];
                int type = descriptors[offset + 1];
                int total = descriptors[offset + 2] | descriptors[offset + 3] << 8;
                if (length < 4 || type != TypeConfiguration || total < length) break;
                if (offset + total > descriptors.Length) total = descriptors.Length - offset;
                var configuration = new byte[total];
                Buffer.BlockCopy(descriptors, offset, configuration, 0, total);
                configurations.Add(configuration);
                offset += total;
            }
            return Compute(device, configurations);
        }

        /// <summary>
        /// The fingerprint for a device descriptor (18 bytes, as on the wire) and
        /// its configuration descriptors. Empty when there is nothing to go by.
        /// </summary>
        public static string Compute(byte[] deviceDescriptor, IList<byte[]> configurations)
        {
            if (deviceDescriptor == null || deviceDescriptor.Length < 18) return "";
            if (configurations == null || configurations.Count == 0) return "";

            using (var picked = new MemoryStream())
            {
                // Class, subclass and protocol of the device.
                picked.Write(deviceDescriptor, 4, 3);
                // Vendor, product, the product's version, and which strings it has.
                // Left out: the USB version and the first packet size, which follow the port.
                picked.Write(deviceDescriptor, 8, 10);

                bool any = false;
                foreach (byte[] configuration in configurations)
                {
                    if (configuration == null || configuration.Length < 9 || configuration[1] != TypeConfiguration) continue;
                    any = true;
                    picked.WriteByte(0xC0);
                    picked.WriteByte(configuration[4]); // how many interfaces

                    // The kinds of function besides input, each named once and in a fixed order.
                    var otherClasses = new SortedSet<byte>();
                    bool inInput = false;
                    int offset = configuration[0];
                    while (offset + 2 <= configuration.Length)
                    {
                        int length = configuration[offset];
                        int type = configuration[offset + 1];
                        // A zero length would loop for ever. A truncated descriptor ends the walk.
                        if (length < 2 || offset + length > configuration.Length) break;
                        if (type == TypeInterface && length >= 9)
                        {
                            inInput = configuration[offset + 5] == ClassHid;
                            if (inInput)
                            {
                                picked.WriteByte(TypeInterface);
                                // Number, alternate setting, endpoints, class, subclass, protocol.
                                picked.Write(configuration, offset + 2, 6);
                            }
                            else
                            {
                                otherClasses.Add(configuration[offset + 5]);
                            }
                        }
                        else if (inInput && type == TypeEndpoint && length >= 7)
                        {
                            picked.WriteByte(TypeEndpoint);
                            picked.WriteByte(configuration[offset + 2]);                 // address and direction
                            picked.WriteByte((byte)(configuration[offset + 3] & 0x03)); // kind of transfer
                        }
                        else if (inInput && type == TypeHid && length >= 9)
                        {
                            picked.WriteByte(TypeHid);
                            // HID version, country, and the length of the report descriptor, which
                            // says how the keys and buttons are laid out.
                            picked.Write(configuration, offset + 2, 7);
                        }
                        offset += length;
                    }
                    picked.WriteByte(0xC1);
                    foreach (byte code in otherClasses) picked.WriteByte(code);
                }
                if (!any) return "";

                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(picked.ToArray());
                    var text = new System.Text.StringBuilder(Prefix, Prefix.Length + 32);
                    for (int i = 0; i < 16; i++) text.Append(hash[i].ToString("X2"));
                    return text.ToString();
                }
            }
        }

        /// <summary>True for a value this version of LOTUS made and can compare.</summary>
        public static bool IsKnownForm(string fingerprint)
        {
            if (fingerprint == null || fingerprint.Length != Prefix.Length + 32) return false;
            if (!fingerprint.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            for (int i = Prefix.Length; i < fingerprint.Length; i++)
            {
                char c = fingerprint[i];
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }
    }
}
