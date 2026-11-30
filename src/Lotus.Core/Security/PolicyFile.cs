using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Lotus.Core
{
    /// <summary>What a policy file held once it was opened.</summary>
    public sealed class PolicyFileContent
    {
        public Policy Policy;
        public DateTime ExportedUtc;
        /// <summary>The LOTUS version that wrote the file.</summary>
        public string Version = "";
    }

    /// <summary>
    /// A policy taken out of LOTUS so that it can be put into LOTUS on another
    /// computer, or back into this one. The store on disk is tied to its PC and
    /// cannot be moved, so the file gets a key of its own, made from a
    /// passphrase the person chooses. Without the passphrase the file is noise,
    /// and a file that was changed in any way is refused.
    ///
    /// Layout, all numbers little-endian:
    ///   8   "LOTUSPF" and a zero byte
    ///   1   format version (1)
    ///   1   how the key is made (1: PBKDF2 with HMAC-SHA256)
    ///   4   rounds of the key derivation
    ///   16  salt, fresh for every file
    ///   n   the policy in the container every LOTUS store uses (see SealedBox)
    /// </summary>
    public static class PolicyFile
    {
        public const string Extension = ".lotuspolicy";
        public const int MinPassphrase = 8;
        public const int MaxPassphrase = 1024;
        public const int DefaultRounds = 600000;
        /// <summary>Far more than a policy needs. Keeps a made-up file from being read into memory whole.</summary>
        public const int MaxFileBytes = 16 * 1024 * 1024;

        private const byte FormatVersion = 1;
        private const byte KdfPbkdf2Sha256 = 1;
        private const int HeaderBytes = 30;
        private const int MinRounds = 1000;
        // A file that asks for more work than this is made up to keep the reader busy.
        private const int MaxRounds = 10000000;

        private static readonly byte[] Magic = { 0x4C, 0x4F, 0x54, 0x55, 0x53, 0x50, 0x46, 0x00 };

        /// <summary>Null when the passphrase can be used, or a sentence that says why it cannot.</summary>
        public static string CheckPassphrase(string passphrase)
        {
            if (string.IsNullOrEmpty(passphrase)) return "Enter a passphrase.";
            if (passphrase.Length < MinPassphrase)
            {
                return "The passphrase needs at least " + MinPassphrase + " characters.";
            }
            if (passphrase.Length > MaxPassphrase) return "The passphrase is too long.";
            return null;
        }

        /// <summary>True when the bytes start like a LOTUS policy file. Says nothing about whether it is intact.</summary>
        public static bool LooksLikePolicyFile(byte[] file)
        {
            if (file == null || file.Length < HeaderBytes) return false;
            for (int i = 0; i < Magic.Length; i++)
            {
                if (file[i] != Magic[i]) return false;
            }
            return true;
        }

        /// <summary>
        /// The policy as it goes into a file. Entries the service made by itself
        /// for a device it let in without approval stay behind, and so do entries
        /// whose time has run out: neither is something a person decided to keep.
        /// </summary>
        public static Policy ForExport(Policy policy, DateTime nowUtc)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            Policy copy = policy.Clone();
            copy.Trusted.RemoveAll(entry => entry.LetIn || entry.IsOver(nowUtc));
            return copy;
        }

        public static byte[] Seal(Policy policy, string passphrase, DateTime nowUtc, int rounds = DefaultRounds)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            string problem = CheckPassphrase(passphrase);
            if (problem != null) throw new ArgumentException(problem, nameof(passphrase));
            if (rounds < MinRounds || rounds > MaxRounds) throw new ArgumentOutOfRangeException(nameof(rounds));

            var root = new Dictionary<string, object>
            {
                ["format"] = (int)FormatVersion,
                ["exported"] = Json.FormatTime(nowUtc),
                ["version"] = LotusPaths.Version,
                ["policy"] = Json.Parse(ForExport(policy, nowUtc).ToJson())
            };
            byte[] plain = Encoding.UTF8.GetBytes(Json.Write(root, false));

            var header = new byte[HeaderBytes];
            Buffer.BlockCopy(Magic, 0, header, 0, Magic.Length);
            header[8] = FormatVersion;
            header[9] = KdfPbkdf2Sha256;
            header[10] = (byte)rounds;
            header[11] = (byte)(rounds >> 8);
            header[12] = (byte)(rounds >> 16);
            header[13] = (byte)(rounds >> 24);
            byte[] salt = Secrets.RandomBytes(16);
            Buffer.BlockCopy(salt, 0, header, 14, 16);

            byte[] key = DeriveKey(passphrase, header, rounds);
            try
            {
                byte[] box = SealedBox.Seal(key, SealedBox.KindPolicyFile, 0, plain);
                var file = new byte[HeaderBytes + box.Length];
                Buffer.BlockCopy(header, 0, file, 0, HeaderBytes);
                Buffer.BlockCopy(box, 0, file, HeaderBytes, box.Length);
                return file;
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
                Array.Clear(plain, 0, plain.Length);
            }
        }

        /// <summary>
        /// Opens a policy file. Throws FormatException with a sentence for the
        /// person at the screen when the file is not a policy file, when the
        /// passphrase is wrong, or when the file was changed after LOTUS wrote it.
        /// </summary>
        public static PolicyFileContent Open(byte[] file, string passphrase)
        {
            if (!LooksLikePolicyFile(file)) throw new FormatException("This is not a LOTUS policy file.");
            if (file.Length > MaxFileBytes) throw new FormatException("The file is far too large to be a LOTUS policy file.");
            if (file[8] != FormatVersion || file[9] != KdfPbkdf2Sha256)
            {
                throw new FormatException("This policy file was written by a newer version of LOTUS.");
            }
            int rounds = file[10] | file[11] << 8 | file[12] << 16 | file[13] << 24;
            if (rounds < MinRounds || rounds > MaxRounds)
            {
                throw new FormatException("This policy file is damaged.");
            }
            if (string.IsNullOrEmpty(passphrase) || passphrase.Length > MaxPassphrase)
            {
                throw new FormatException(WrongOrChanged);
            }

            var header = new byte[HeaderBytes];
            Buffer.BlockCopy(file, 0, header, 0, HeaderBytes);
            var box = new byte[file.Length - HeaderBytes];
            Buffer.BlockCopy(file, HeaderBytes, box, 0, box.Length);

            byte[] plain;
            byte[] key = DeriveKey(passphrase, header, rounds);
            try
            {
                plain = SealedBox.Open(key, SealedBox.KindPolicyFile, box, out long _);
            }
            catch (FormatException)
            {
                // A wrong passphrase and a changed file look the same from here, by design.
                throw new FormatException(WrongOrChanged);
            }
            finally
            {
                Array.Clear(key, 0, key.Length);
            }

            try
            {
                Dictionary<string, object> root = Json.AsObject(Json.Parse(Encoding.UTF8.GetString(plain)));
                Dictionary<string, object> policy =
                    Json.AsObject(root != null && root.TryGetValue("policy", out object p) ? p : null);
                if (policy == null) throw new FormatException("It holds no policy.");
                if (Json.GetInt(root, "format", FormatVersion) > FormatVersion)
                {
                    throw new FormatException("It was written by a newer version of LOTUS.");
                }
                var content = new PolicyFileContent
                {
                    Policy = Policy.FromJson(Json.Write(policy, false)),
                    ExportedUtc = Json.ParseTime(Json.GetString(root, "exported", null), DateTime.MinValue),
                    Version = TextSafety.Clean(Json.GetString(root, "version", ""), 40)
                };
                // A file is only ever written through ForExport. One that holds such an
                // entry anyway was put together by other means, and the entry is not kept.
                content.Policy.Trusted.RemoveAll(entry => entry.LetIn);
                return content;
            }
            catch (FormatException ex)
            {
                throw new FormatException("The policy in the file could not be read. " + ex.Message);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        private const string WrongOrChanged = "The passphrase is wrong, or the file was changed after LOTUS wrote it.";

        /// <summary>
        /// The key for one file. The passphrase is stretched with the file's salt,
        /// and the result is tied to every byte of the header, so that no part of
        /// the header can be swapped without the seal breaking.
        /// </summary>
        private static byte[] DeriveKey(string passphrase, byte[] header, int rounds)
        {
            byte[] secret = Encoding.UTF8.GetBytes(passphrase);
            var salt = new byte[16];
            Buffer.BlockCopy(header, 14, salt, 0, 16);
            byte[] stretched = Pbkdf2Sha256(secret, salt, rounds);
            try
            {
                using (var hmac = new HMACSHA256(stretched)) return hmac.ComputeHash(header);
            }
            finally
            {
                Array.Clear(secret, 0, secret.Length);
                Array.Clear(stretched, 0, stretched.Length);
            }
        }

        /// <summary>
        /// PBKDF2 with HMAC-SHA256, 32 bytes out. Written out here because the
        /// .NET Framework LOTUS runs on only offers it with SHA-1.
        /// </summary>
        internal static byte[] Pbkdf2Sha256(byte[] secret, byte[] salt, int rounds)
        {
#if NET6_0_OR_GREATER
            return Rfc2898DeriveBytes.Pbkdf2(secret, salt, rounds, HashAlgorithmName.SHA256, 32);
#else
            using (var hmac = new HMACSHA256(secret))
            {
                var first = new byte[salt.Length + 4];
                Buffer.BlockCopy(salt, 0, first, 0, salt.Length);
                first[salt.Length + 3] = 1; // the number of the one block that is needed
                byte[] round = hmac.ComputeHash(first);
                var result = (byte[])round.Clone();
                for (int i = 1; i < rounds; i++)
                {
                    round = hmac.ComputeHash(round);
                    for (int j = 0; j < result.Length; j++) result[j] ^= round[j];
                }
                Array.Clear(round, 0, round.Length);
                return result;
            }
#endif
        }
    }

    /// <summary>What bringing a policy file in would do on this computer.</summary>
    public sealed class ImportPlan
    {
        /// <summary>The policy to send to the service.</summary>
        public Policy Next;
        /// <summary>False when the policy in force is the same already.</summary>
        public bool Changes;
        /// <summary>Trust entries from the file that this computer did not have.</summary>
        public int NewEntries;
        /// <summary>
        /// Entries in the file for a device without a serial number. Such an entry
        /// names a USB port of the computer it was made on and matches nowhere else.
        /// </summary>
        public int PortBound;
        /// <summary>Keyboards and mice that work now and were put on the trusted list so that they keep working.</summary>
        public List<TrustEntry> KeptWorking = new List<TrustEntry>();
        /// <summary>Devices that work now and that the new policy switches off.</summary>
        public List<UsbDevice> SwitchedOff = new List<UsbDevice>();
    }

    public static class PolicyImport
    {
        /// <param name="current">The policy in force.</param>
        /// <param name="fromFile">The policy the file held.</param>
        /// <param name="trustedOnly">Take the trusted list from the file and leave the switches as they are.</param>
        /// <param name="keepInput">
        /// Put the keyboards and mice that work right now on the trusted list when
        /// the new policy would switch them off. A policy made on another computer
        /// knows nothing about the keyboard on this one.
        /// </param>
        /// <param name="connected">The USB devices on this computer.</param>
        public static ImportPlan Plan(Policy current, Policy fromFile, bool trustedOnly, bool keepInput,
            IEnumerable<UsbDevice> connected)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (fromFile == null) throw new ArgumentNullException(nameof(fromFile));

            var plan = new ImportPlan();
            foreach (TrustEntry entry in fromFile.Trusted)
            {
                if (IsPortBound(entry)) plan.PortBound++;
                if (!current.Trusted.Exists(e => e.Kind == entry.Kind && e.Id == entry.Id && !e.LetIn)) plan.NewEntries++;
            }

            if (trustedOnly)
            {
                plan.Next = current.Clone();
                int added = 0;
                foreach (TrustEntry entry in fromFile.Clone().Trusted)
                {
                    if (plan.Next.Trusted.Count >= Policy.MaxTrusted) break;
                    if (plan.Next.AddTrust(entry)) added++;
                }
                plan.NewEntries = added;
            }
            else
            {
                plan.Next = fromFile.Clone();
            }

            if (plan.Next.Armed && connected != null)
            {
                var keep = new List<UsbDevice>();
                foreach (UsbDevice device in connected)
                {
                    if (device == null || !device.Started) continue;
                    if (PolicyEngine.Evaluate(current, device, TimeSpan.MaxValue).IsBlock) continue;
                    if (!PolicyEngine.Evaluate(plan.Next, device, TimeSpan.MaxValue).IsBlock) continue;
                    if (keepInput && (device.Kinds & DeviceKinds.Input) != 0) keep.Add(device);
                    else plan.SwitchedOff.Add(device);
                }
                // A list that is full cannot take them. They are then named with the others.
                foreach (UsbDevice device in keep)
                {
                    List<TrustEntry> added = plan.Next.Trusted.Count < Policy.MaxTrusted
                        ? plan.Next.TrustAll(new[] { device })
                        : new List<TrustEntry>();
                    if (PolicyEngine.Evaluate(plan.Next, device, TimeSpan.MaxValue).IsBlock) plan.SwitchedOff.Add(device);
                    else plan.KeptWorking.AddRange(added);
                }
            }

            plan.Changes = plan.Next.ToJson() != current.ToJson();
            return plan;
        }

        /// <summary>
        /// What the import would do, in sentences for the person at the screen.
        /// The app, the Windows command line and the Linux command line all say
        /// it with these words.
        /// </summary>
        public static List<string> Describe(ImportPlan plan, PolicyFileContent file, bool trustedOnly)
        {
            var lines = new List<string>();
            string from = string.IsNullOrEmpty(file.Version) ? "LOTUS" : "LOTUS " + file.Version;
            lines.Add(file.ExportedUtc == DateTime.MinValue
                ? "The file was written by " + from + "."
                : "The file was written by " + from + " on " +
                  file.ExportedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm",
                      System.Globalization.CultureInfo.InvariantCulture) + ".");
            if (!plan.Changes)
            {
                lines.Add("It holds what is in force on this computer already. Nothing would change.");
                return lines;
            }
            if (trustedOnly)
            {
                lines.Add(plan.NewEntries == 1
                    ? "It adds one entry to the trusted list. The switches stay as they are."
                    : "It adds " + plan.NewEntries + " entries to the trusted list. The switches stay as they are.");
            }
            else
            {
                lines.Add("After the import LOTUS is " + GuardWorker.Summarize(plan.Next));
            }
            if (plan.PortBound > 0)
            {
                lines.Add(plan.PortBound == 1
                    ? "One entry in the file names a USB port of the computer it was made on. It matches nothing on another computer."
                    : plan.PortBound + " entries in the file name a USB port of the computer they were made on. They match nothing on another computer.");
            }
            return lines;
        }

        /// <summary>
        /// True for an entry that names one device by the USB port it sits in. Windows
        /// and Linux both build such an ID themselves when a device has no serial
        /// number, and it is different on every computer.
        /// </summary>
        public static bool IsPortBound(TrustEntry entry)
        {
            if (entry == null || entry.Kind != TrustKind.Device) return false;
            int cut = entry.Id.LastIndexOf('\\');
            return cut >= 0 && !UsbClassifier.LooksLikeSerial(entry.Id.Substring(cut + 1));
        }
    }

    /// <summary>Gets a passphrase at a command line without showing it.</summary>
    public static class PassphrasePrompt
    {
        /// <summary>
        /// Asks at the console and hides what is typed. When the input comes from
        /// a pipe or a file, one line is read from it instead. Null when there was
        /// nothing to read.
        /// </summary>
        public static string Read(string prompt)
        {
            if (Console.IsInputRedirected) return Console.In.ReadLine();
            Console.Write(prompt);
            var typed = new StringBuilder();
            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (typed.Length > 0) typed.Length--;
                    continue;
                }
                if (key.KeyChar != '\0' && !char.IsControl(key.KeyChar)) typed.Append(key.KeyChar);
            }
            Console.WriteLine();
            return typed.ToString();
        }

        /// <summary>The first line of a file, for scripts. A line break at the end is not part of the passphrase.</summary>
        public static string FromFile(string path)
        {
            using (var reader = new System.IO.StreamReader(path, Encoding.UTF8))
            {
                return reader.ReadLine() ?? "";
            }
        }
    }
}
