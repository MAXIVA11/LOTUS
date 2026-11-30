using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Lotus.Core;
using Xunit;

namespace Lotus.Tests
{
    /// <summary>The policy as a file: what is in it, who can open it, and what bringing it in does.</summary>
    public class PolicyFileTests
    {
        private const string Passphrase = "nine green lanterns";
        // The tests open hundreds of files. The real number of rounds would make that take minutes.
        private const int Rounds = 1000;
        private static readonly DateTime Now = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

        private static Policy Sample()
        {
            var policy = new Policy
            {
                Armed = true, Storage = StorageMode.Block, Pnp = PnpMode.Block, Input = InputRule.Approve, Strict = true
            };
            policy.AddTrust(TrustEntry.ForDevice(Devices.Stick()));
            policy.AddTrust(TrustEntry.ForModel(Devices.Mouse()));
            policy.AddTrust(new TrustEntry { Kind = TrustKind.Vendor, Id = "VID_046D", Name = "Everything from Logitech" });
            return policy;
        }

        private static byte[] Seal(Policy policy, string passphrase = Passphrase)
        {
            return PolicyFile.Seal(policy, passphrase, Now, Rounds);
        }

        private static string Hex(byte[] bytes)
        {
            return string.Concat(bytes.Select(b => b.ToString("x2")));
        }

        // ---------- the key ----------

        [Fact]
        public void The_key_derivation_gives_the_published_test_values()
        {
            byte[] secret = Encoding.ASCII.GetBytes("password");
            byte[] salt = Encoding.ASCII.GetBytes("salt");
            Assert.Equal("120fb6cffcf8b32c43e7225256c4f837a86548c92ccc35480805987cb70be17b",
                Hex(PolicyFile.Pbkdf2Sha256(secret, salt, 1)));
            Assert.Equal("ae4d0c95af6b46d32d0adff928f06dd02a303f8ef3c251dfd6e2d85a95474c43",
                Hex(PolicyFile.Pbkdf2Sha256(secret, salt, 2)));
            Assert.Equal("c5e478d59288c841aa530db6845c4c8d962893a001ce4e11a4963873aa98134a",
                Hex(PolicyFile.Pbkdf2Sha256(secret, salt, 4096)));
        }

        // ---------- writing and opening ----------

        [Fact]
        public void A_policy_comes_back_out_of_its_file_as_it_went_in()
        {
            Policy policy = Sample();
            PolicyFileContent content = PolicyFile.Open(Seal(policy), Passphrase);
            Assert.Equal(policy.ToJson(), content.Policy.ToJson());
            Assert.Equal(Now, content.ExportedUtc);
            Assert.Equal(LotusPaths.Version, content.Version);
        }

        [Fact]
        public void The_file_shows_nothing_of_the_policy_to_someone_without_the_passphrase()
        {
            byte[] file = Seal(Sample());
            string asText = Encoding.ASCII.GetString(file);
            Assert.DoesNotContain("VID_", asText);
            Assert.DoesNotContain("trusted", asText);
            Assert.DoesNotContain("Logitech", asText);
            Assert.True(PolicyFile.LooksLikePolicyFile(file));
        }

        [Fact]
        public void Two_files_of_the_same_policy_share_no_key_and_have_the_same_size()
        {
            byte[] first = Seal(Sample());
            byte[] second = Seal(Sample());
            Assert.Equal(first.Length, second.Length);
            Assert.NotEqual(Hex(first), Hex(second));
            // The salt, and with it the key, is new every time.
            Assert.NotEqual(Hex(first.Skip(14).Take(16).ToArray()), Hex(second.Skip(14).Take(16).ToArray()));

            // The size does not give away a short trusted list against an empty one.
            Assert.Equal(first.Length, Seal(new Policy()).Length);
        }

        [Fact]
        public void A_wrong_passphrase_opens_nothing()
        {
            byte[] file = Seal(Sample());
            foreach (string wrong in new[] { "nine green lantern", "Nine green lanterns", "nine green lanterns ", "", null })
            {
                FormatException refused = Assert.Throws<FormatException>(() => PolicyFile.Open(file, wrong));
                Assert.Contains("passphrase is wrong", refused.Message);
            }
        }

        [Fact]
        public void A_passphrase_may_use_any_writing_system()
        {
            const string passphrase = "סיסמה ארוכה מאוד 密碼";
            Policy policy = Sample();
            Assert.Equal(policy.ToJson(), PolicyFile.Open(Seal(policy, passphrase), passphrase).Policy.ToJson());
        }

        [Fact]
        public void A_file_changed_in_any_one_place_is_refused()
        {
            byte[] file = Seal(Sample());
            for (int i = 0; i < file.Length; i++)
            {
                var changed = (byte[])file.Clone();
                changed[i] ^= 0x01;
                Assert.Throws<FormatException>(() => PolicyFile.Open(changed, Passphrase));
            }
        }

        [Fact]
        public void A_file_that_is_cut_short_or_made_longer_is_refused()
        {
            byte[] file = Seal(Sample());
            foreach (int length in new[] { 0, 1, 8, 29, 30, 31, 66, file.Length - 32, file.Length - 1 })
            {
                Assert.Throws<FormatException>(() => PolicyFile.Open(file.Take(length).ToArray(), Passphrase));
            }
            Assert.Throws<FormatException>(() => PolicyFile.Open(file.Concat(new byte[16]).ToArray(), Passphrase));
            Assert.Throws<FormatException>(() => PolicyFile.Open(null, Passphrase));
        }

        [Fact]
        public void Other_files_are_told_apart_from_a_policy_file()
        {
            Assert.False(PolicyFile.LooksLikePolicyFile(Encoding.UTF8.GetBytes(Sample().ToJson())));
            // The store on disk has a container of its own and a key of its own.
            byte[] store = SealedBox.Seal(new byte[32], SealedBox.KindPolicy, 1, Encoding.UTF8.GetBytes(Sample().ToJson()));
            Assert.False(PolicyFile.LooksLikePolicyFile(store));
            FormatException refused = Assert.Throws<FormatException>(() => PolicyFile.Open(store, Passphrase));
            Assert.Equal("This is not a LOTUS policy file.", refused.Message);
        }

        [Fact]
        public void A_file_from_a_later_format_says_so()
        {
            byte[] file = Seal(Sample());
            file[8] = 2;
            FormatException refused = Assert.Throws<FormatException>(() => PolicyFile.Open(file, Passphrase));
            Assert.Contains("newer version", refused.Message);
        }

        [Fact]
        public void A_file_that_asks_for_absurd_work_is_refused_before_any_work_is_done()
        {
            byte[] file = Seal(Sample());
            file[10] = 0xFF; file[11] = 0xFF; file[12] = 0xFF; file[13] = 0x7F;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.Throws<FormatException>(() => PolicyFile.Open(file, Passphrase));
            Assert.True(watch.ElapsedMilliseconds < 1000);

            file[10] = 1; file[11] = 0; file[12] = 0; file[13] = 0;
            Assert.Throws<FormatException>(() => PolicyFile.Open(file, Passphrase));
        }

        [Fact]
        public void A_passphrase_has_to_be_long_enough()
        {
            Assert.NotNull(PolicyFile.CheckPassphrase(null));
            Assert.NotNull(PolicyFile.CheckPassphrase(""));
            Assert.NotNull(PolicyFile.CheckPassphrase("seven77"));
            Assert.Null(PolicyFile.CheckPassphrase("eight888"));
            Assert.NotNull(PolicyFile.CheckPassphrase(new string('a', PolicyFile.MaxPassphrase + 1)));
            Assert.Throws<ArgumentException>(() => Seal(Sample(), "short"));
        }

        [Fact]
        public void What_the_service_let_in_by_itself_and_what_has_run_out_stays_behind()
        {
            Policy policy = Sample();
            TrustEntry letIn = TrustEntry.ForDevice(Devices.Keyboard());
            letIn.LetIn = true;
            policy.AddTrust(letIn);
            TrustEntry over = TrustEntry.ForDevice(Devices.Phone());
            over.UntilUtc = Now.AddMinutes(-1);
            policy.AddTrust(over);
            TrustEntry running = TrustEntry.ForDevice(Devices.Headset());
            running.UntilUtc = Now.AddDays(3);
            policy.AddTrust(running);

            Policy back = PolicyFile.Open(Seal(policy), Passphrase).Policy;
            Assert.DoesNotContain(back.Trusted, e => e.Id == Devices.KeyboardId);
            Assert.DoesNotContain(back.Trusted, e => e.Id == Devices.PhoneId);
            TrustEntry kept = back.Trusted.Single(e => e.Id == Devices.HeadsetId);
            Assert.Equal(Now.AddDays(3), kept.UntilUtc);
            // The policy in force is not touched by writing the file.
            Assert.Equal(6, policy.Trusted.Count);
        }

        [Fact]
        public void A_full_trusted_list_fits_in_a_file()
        {
            var policy = new Policy { Armed = true };
            for (int i = 0; i < Policy.MaxTrusted; i++)
            {
                policy.AddTrust(new TrustEntry
                {
                    Kind = TrustKind.Device, Id = @"USB\VID_0781&PID_5567\SERIAL" + i.ToString("D8"),
                    Name = "SanDisk Cruzer Blade USB Device number " + i, Functions = new List<string> { "08" }
                });
            }
            byte[] file = Seal(policy);
            Assert.True(file.Length < PolicyFile.MaxFileBytes);
            Assert.Equal(Policy.MaxTrusted, PolicyFile.Open(file, Passphrase).Policy.Trusted.Count);
        }

        // ---------- bringing a file in ----------

        private static List<UsbDevice> Desk()
        {
            return new List<UsbDevice> { Devices.Keyboard(), Devices.Mouse(), Devices.Headset(), Devices.Stick(), Devices.Hub() };
        }

        [Fact]
        public void An_import_replaces_the_switches_and_the_trusted_list()
        {
            var current = new Policy();
            current.AddTrust(TrustEntry.ForDevice(Devices.Phone()));
            ImportPlan plan = PolicyImport.Plan(current, Sample(), false, false, null);
            Assert.True(plan.Changes);
            Assert.Equal(Sample().ToJson(), plan.Next.ToJson());
            Assert.Equal(3, plan.NewEntries);
        }

        [Fact]
        public void With_trusted_only_the_switches_stay_and_the_entries_are_added()
        {
            var current = new Policy { Armed = true, Storage = StorageMode.ReadOnly };
            current.AddTrust(TrustEntry.ForDevice(Devices.Phone()));
            current.AddTrust(TrustEntry.ForDevice(Devices.Stick()));

            ImportPlan plan = PolicyImport.Plan(current, Sample(), true, true, Desk());
            Assert.True(plan.Changes);
            Assert.True(plan.Next.SettingsEqual(current));
            Assert.Equal(2, plan.NewEntries);
            Assert.Equal(4, plan.Next.Trusted.Count);
            Assert.Contains(plan.Next.Trusted, e => e.Id == Devices.PhoneId);
            Assert.Empty(plan.KeptWorking);
            Assert.Empty(plan.SwitchedOff);

            // A second import of the same file changes nothing.
            ImportPlan again = PolicyImport.Plan(plan.Next, Sample(), true, true, Desk());
            Assert.False(again.Changes);
            Assert.Equal(0, again.NewEntries);
        }

        [Fact]
        public void The_keyboard_and_mouse_of_this_computer_keep_working_after_an_import()
        {
            // The file comes from another computer and knows the mouse model, not this keyboard.
            ImportPlan plan = PolicyImport.Plan(new Policy(), Sample(), false, true, Desk());
            Assert.Contains(plan.KeptWorking, e => e.Id == "VID_1A2C&PID_2D23"); // no serial number, so the model
            Assert.Contains(plan.KeptWorking, e => e.Id == Devices.HeadsetId);
            Assert.DoesNotContain(plan.KeptWorking, e => e.Id.Contains("046D")); // covered by the file already
            foreach (UsbDevice device in new[] { Devices.Keyboard(), Devices.Mouse(), Devices.Headset() })
            {
                Assert.False(PolicyEngine.Evaluate(plan.Next, device, TimeSpan.MaxValue).IsBlock);
            }
            // The hub is not an input device. It is named, not rescued. The stick is trusted by the file.
            Assert.Equal(new[] { Devices.HubId }, plan.SwitchedOff.Select(d => d.InstanceId).ToArray());
        }

        [Fact]
        public void An_exact_import_names_every_device_it_switches_off()
        {
            ImportPlan plan = PolicyImport.Plan(new Policy(), Sample(), false, false, Desk());
            Assert.Empty(plan.KeptWorking);
            Assert.Equal(Sample().ToJson(), plan.Next.ToJson());
            Assert.Equal(new[] { Devices.KeyboardId, Devices.HeadsetId, Devices.HubId }.OrderBy(x => x).ToArray(),
                plan.SwitchedOff.Select(d => d.InstanceId).OrderBy(x => x).ToArray());
        }

        [Fact]
        public void A_device_that_is_off_already_or_built_in_is_not_named()
        {
            var current = new Policy { Armed = true, Storage = StorageMode.Block };
            Policy file = Sample();
            file.Trusted.Clear();
            UsbDevice stick = Devices.Stick();
            UsbDevice unplugged = Devices.Phone();
            unplugged.Started = false;
            ImportPlan plan = PolicyImport.Plan(current, file, false, true,
                new List<UsbDevice> { stick, unplugged, Devices.BuiltInWebcam() });
            Assert.Empty(plan.SwitchedOff);
            Assert.Empty(plan.KeptWorking);
        }

        [Fact]
        public void A_disarmed_policy_from_a_file_switches_nothing_off()
        {
            Policy file = Sample();
            file.Armed = false;
            ImportPlan plan = PolicyImport.Plan(new Policy { Armed = true }, file, false, true, Desk());
            Assert.Empty(plan.SwitchedOff);
            Assert.Empty(plan.KeptWorking);
            Assert.Equal(file.ToJson(), plan.Next.ToJson());
        }

        [Fact]
        public void An_entry_that_names_a_usb_port_is_counted()
        {
            Policy file = Sample();
            file.AddTrust(TrustEntry.ForDevice(Devices.Keyboard()));                                      // Windows, no serial
            file.AddTrust(new TrustEntry { Kind = TrustKind.Device, Id = @"USB\VID_1A2C&PID_2D23\P&1-4.2" }); // Linux, no serial
            ImportPlan plan = PolicyImport.Plan(new Policy(), file, false, false, null);
            Assert.Equal(2, plan.PortBound);

            Assert.True(PolicyImport.IsPortBound(file.Trusted.Single(e => e.Id == Devices.KeyboardId)));
            Assert.False(PolicyImport.IsPortBound(TrustEntry.ForDevice(Devices.Stick())));
            Assert.False(PolicyImport.IsPortBound(TrustEntry.ForModel(Devices.Keyboard())));
            Assert.False(PolicyImport.IsPortBound(null));
        }

        [Fact]
        public void An_import_never_makes_the_trusted_list_longer_than_it_may_be()
        {
            var current = new Policy();
            for (int i = 0; i < Policy.MaxTrusted - 1; i++)
            {
                current.Trusted.Add(new TrustEntry { Kind = TrustKind.Vendor, Id = "VID_" + i.ToString("X4") + "X" });
            }
            ImportPlan plan = PolicyImport.Plan(current, Sample(), true, true, Desk());
            Assert.Equal(Policy.MaxTrusted, plan.Next.Trusted.Count);
            Assert.Equal(1, plan.NewEntries);

            // An armed policy with a full list: the keyboard cannot be rescued, so it is named.
            Policy full = Sample();
            while (full.Trusted.Count < Policy.MaxTrusted)
            {
                full.Trusted.Add(new TrustEntry { Kind = TrustKind.Vendor, Id = "VID_" + full.Trusted.Count.ToString("X4") + "X" });
            }
            ImportPlan second = PolicyImport.Plan(new Policy(), full, false, true, Desk());
            Assert.Equal(Policy.MaxTrusted, second.Next.Trusted.Count);
            Assert.Contains(second.SwitchedOff, d => d.InstanceId == Devices.KeyboardId);
            Assert.Empty(second.KeptWorking);
        }

        [Fact]
        public void The_description_says_what_the_import_does()
        {
            var file = new PolicyFileContent { Policy = Sample(), ExportedUtc = Now, Version = "1.8.0" };
            file.Policy.AddTrust(TrustEntry.ForDevice(Devices.Keyboard()));
            List<string> lines = PolicyImport.Describe(PolicyImport.Plan(new Policy(), file.Policy, false, true, Desk()), file, false);
            Assert.StartsWith("The file was written by LOTUS 1.8.0 on ", lines[0]);
            Assert.Contains(lines, l => l.StartsWith("After the import LOTUS is armed, removable storage blocked"));
            Assert.Contains(lines, l => l.StartsWith("One entry in the file names a USB port"));

            List<string> trusted = PolicyImport.Describe(PolicyImport.Plan(new Policy(), file.Policy, true, true, Desk()), file, true);
            Assert.Contains("It adds 4 entries to the trusted list. The switches stay as they are.", trusted);

            List<string> same = PolicyImport.Describe(PolicyImport.Plan(file.Policy, file.Policy, false, true, Desk()), file, false);
            Assert.Contains(same, l => l.Contains("Nothing would change"));
        }
    }
}
