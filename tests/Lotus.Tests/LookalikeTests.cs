using System;
using System.Collections.Generic;
using System.Linq;
using Lotus.Core;
using Xunit;

namespace Lotus.Tests
{
    /// <summary>
    /// A device that copies the name and number of a trusted one: what LOTUS
    /// remembers about a device's look, and what happens when the look differs.
    /// </summary>
    public class LookalikeTests
    {
        // ---------- descriptors, as a device sends them ----------

        private static byte[] DeviceDescriptor(ushort vid = 0x1A2C, ushort pid = 0x2D23, ushort version = 0x0110,
            ushort usb = 0x0200, byte firstPacket = 8, byte serialIndex = 0)
        {
            return new byte[]
            {
                18, 1, (byte)usb, (byte)(usb >> 8), 0, 0, 0, firstPacket,
                (byte)vid, (byte)(vid >> 8), (byte)pid, (byte)(pid >> 8), (byte)version, (byte)(version >> 8),
                1, 2, serialIndex, 1
            };
        }

        /// <summary>A keyboard the way real ones are built: a boot keyboard and a second interface for the media keys.</summary>
        private static byte[] KeyboardConfiguration(ushort packet = 8, byte interval = 10, byte power = 50,
            ushort reportLength = 65, byte secondEndpoint = 0x82, bool mediaKeys = true)
        {
            var bytes = new List<byte>
            {
                9, 2, 0, 0, (byte)(mediaKeys ? 2 : 1), 1, 0, 0xA0, power,
                9, 4, 0, 0, 1, 3, 1, 1, 0,
                9, 0x21, 0x11, 0x01, 0, 1, 0x22, (byte)reportLength, (byte)(reportLength >> 8),
                7, 5, 0x81, 3, (byte)packet, (byte)(packet >> 8), interval
            };
            if (mediaKeys)
            {
                bytes.AddRange(new byte[]
                {
                    9, 4, 1, 0, 1, 3, 0, 0, 0,
                    9, 0x21, 0x11, 0x01, 0, 1, 0x22, 101, 0,
                    7, 5, secondEndpoint, 3, (byte)packet, (byte)(packet >> 8), interval
                });
            }
            bytes[2] = (byte)bytes.Count;
            bytes[3] = (byte)(bytes.Count >> 8);
            return bytes.ToArray();
        }

        private static string Look(byte[] device, params byte[][] configurations)
        {
            return UsbFingerprint.Compute(device, configurations);
        }

        private static readonly string RealLook = Look(DeviceDescriptor(), KeyboardConfiguration());
        /// <summary>What an injection stick shows when told to use the keyboard's vendor and product ID: one plain interface.</summary>
        private static readonly string CopyLook = Look(DeviceDescriptor(version: 0x0100), KeyboardConfiguration(mediaKeys: false));

        private static UsbDevice Keyboard(string look)
        {
            UsbDevice keyboard = Devices.Keyboard();
            keyboard.Fingerprint = look;
            return keyboard;
        }

        private static Decision Judge(Policy policy, UsbDevice device, TimeSpan? seenFor = null)
        {
            return PolicyEngine.Evaluate(policy, device, seenFor ?? TimeSpan.MaxValue);
        }

        private static Policy ApproveNew()
        {
            return new Policy { Armed = true, Input = InputRule.Approve };
        }

        // ---------- the look ----------

        [Fact]
        public void A_look_is_a_short_value_in_a_known_form()
        {
            Assert.True(UsbFingerprint.IsKnownForm(RealLook));
            Assert.StartsWith(UsbFingerprint.Prefix, RealLook);
            Assert.Equal(UsbFingerprint.Prefix.Length + 32, RealLook.Length);
            Assert.Equal(RealLook, Look(DeviceDescriptor(), KeyboardConfiguration()));

            Assert.False(UsbFingerprint.IsKnownForm(""));
            Assert.False(UsbFingerprint.IsKnownForm(null));
            Assert.False(UsbFingerprint.IsKnownForm("B7-" + RealLook.Substring(3)));
            Assert.False(UsbFingerprint.IsKnownForm(RealLook.ToLowerInvariant()));
            Assert.False(UsbFingerprint.IsKnownForm(RealLook + "0"));
        }

        [Fact]
        public void The_look_is_the_same_in_a_fast_port_and_in_a_slow_one()
        {
            // A device reports another USB version, other packet sizes, other timing and
            // another power figure depending on the port. None of that is the device changing.
            Assert.Equal(RealLook, Look(DeviceDescriptor(usb: 0x0320, firstPacket: 9), KeyboardConfiguration()));
            Assert.Equal(RealLook, Look(DeviceDescriptor(usb: 0x0110, firstPacket: 64), KeyboardConfiguration()));
            Assert.Equal(RealLook, Look(DeviceDescriptor(), KeyboardConfiguration(packet: 1024, interval: 4, power: 112)));
        }

        /// <summary>
        /// A USB 3 drive as it describes itself on a slow port and on a fast one. On the fast port it
        /// has another name for its configuration, larger packets, an extra descriptor behind every
        /// endpoint, and a second way of talking to its disk with four endpoints of its own.
        /// </summary>
        private static byte[] DriveConfiguration(bool fastPort)
        {
            var bytes = new List<byte> { 9, 2, 0, 0, 1, 1, (byte)(fastPort ? 6 : 5), (byte)(fastPort ? 0x80 : 0xC0), (byte)(fastPort ? 112 : 250) };
            ushort packet = (ushort)(fastPort ? 1024 : 512);
            void Endpoint(byte address)
            {
                bytes.AddRange(new byte[] { 7, 5, address, 2, (byte)packet, (byte)(packet >> 8), 0 });
                if (fastPort) bytes.AddRange(new byte[] { 6, 0x30, 15, 0, 0, 0 });
            }
            bytes.AddRange(new byte[] { 9, 4, 0, 0, 2, 8, 6, 0x50, 0 });
            Endpoint(0x81);
            Endpoint(0x02);
            if (fastPort)
            {
                bytes.AddRange(new byte[] { 9, 4, 0, 1, 4, 8, 6, 0x62, 0 });
                Endpoint(0x81);
                Endpoint(0x02);
                Endpoint(0x83);
                Endpoint(0x04);
            }
            bytes[2] = (byte)bytes.Count;
            bytes[3] = (byte)(bytes.Count >> 8);
            return bytes.ToArray();
        }

        [Fact]
        public void A_drive_looks_the_same_on_a_fast_port_although_it_describes_itself_differently_there()
        {
            byte[] slow = DeviceDescriptor(vid: 0x0781, pid: 0x5583, version: 0x0100, usb: 0x0210, firstPacket: 64, serialIndex: 3);
            byte[] fast = DeviceDescriptor(vid: 0x0781, pid: 0x5583, version: 0x0100, usb: 0x0320, firstPacket: 9, serialIndex: 3);
            string onSlow = Look(slow, DriveConfiguration(false));
            string onFast = Look(fast, DriveConfiguration(true));
            Assert.True(UsbFingerprint.IsKnownForm(onSlow));
            Assert.Equal(onSlow, onFast);

            // The version of the product still counts, and so does a function it did not have.
            Assert.NotEqual(onSlow, Look(DeviceDescriptor(vid: 0x0781, pid: 0x5583, version: 0x0101, serialIndex: 3), DriveConfiguration(false)));
            byte[] withKeyboard = DriveConfiguration(false).Concat(new byte[] { 9, 4, 1, 0, 1, 3, 1, 1, 0 }).ToArray();
            withKeyboard[2] = (byte)withKeyboard.Length;
            withKeyboard[4] = 2;
            Assert.NotEqual(onSlow, Look(slow, withKeyboard));
        }

        [Fact]
        public void The_look_changes_with_what_an_attack_tool_does_not_let_its_user_set()
        {
            var others = new[]
            {
                Look(DeviceDescriptor(version: 0x0100), KeyboardConfiguration()),      // the product's version
                Look(DeviceDescriptor(serialIndex: 3), KeyboardConfiguration()),       // has a serial number, or not
                Look(DeviceDescriptor(), KeyboardConfiguration(mediaKeys: false)),     // how many interfaces
                Look(DeviceDescriptor(), KeyboardConfiguration(reportLength: 63)),     // the layout of its keys
                Look(DeviceDescriptor(), KeyboardConfiguration(secondEndpoint: 0x83)), // which endpoints
                Look(DeviceDescriptor(pid: 0x2D24), KeyboardConfiguration()),
                CopyLook
            };
            foreach (string other in others)
            {
                Assert.True(UsbFingerprint.IsKnownForm(other));
                Assert.NotEqual(RealLook, other);
            }
            Assert.Equal(others.Length, others.Distinct().Count());
        }

        [Fact]
        public void A_second_configuration_is_part_of_the_look()
        {
            string two = Look(DeviceDescriptor(), KeyboardConfiguration(), KeyboardConfiguration(mediaKeys: false));
            Assert.NotEqual(RealLook, two);
            Assert.NotEqual(two, Look(DeviceDescriptor(), KeyboardConfiguration(mediaKeys: false), KeyboardConfiguration()));
        }

        [Fact]
        public void The_bytes_in_one_piece_give_the_same_look_as_the_parts()
        {
            byte[] blob = DeviceDescriptor().Concat(KeyboardConfiguration()).ToArray();
            Assert.Equal(RealLook, UsbFingerprint.FromBlob(blob));
            byte[] two = blob.Concat(KeyboardConfiguration(mediaKeys: false)).ToArray();
            Assert.Equal(Look(DeviceDescriptor(), KeyboardConfiguration(), KeyboardConfiguration(mediaKeys: false)),
                UsbFingerprint.FromBlob(two));
        }

        [Fact]
        public void Bytes_that_are_not_descriptors_give_no_look_and_never_hang()
        {
            Assert.Equal("", UsbFingerprint.FromBlob(null));
            Assert.Equal("", UsbFingerprint.FromBlob(new byte[0]));
            Assert.Equal("", UsbFingerprint.FromBlob(new byte[17]));
            Assert.Equal("", UsbFingerprint.FromBlob(DeviceDescriptor()));                 // no configuration
            Assert.Equal("", UsbFingerprint.Compute(DeviceDescriptor(), new List<byte[]>()));
            Assert.Equal("", UsbFingerprint.Compute(DeviceDescriptor(), new List<byte[]> { new byte[9] }));
            Assert.Equal("", UsbFingerprint.Compute(new byte[4], new List<byte[]> { KeyboardConfiguration() }));

            // A descriptor that claims a length of zero, and one that is cut off halfway.
            byte[] zero = KeyboardConfiguration();
            zero[9] = 0;
            Assert.True(UsbFingerprint.IsKnownForm(Look(DeviceDescriptor(), zero)));
            byte[] cut = KeyboardConfiguration().Take(30).ToArray();
            Assert.True(UsbFingerprint.IsKnownForm(Look(DeviceDescriptor(), cut)));
            var random = new Random(7);
            for (int i = 0; i < 2000; i++)
            {
                var noise = new byte[random.Next(0, 200)];
                random.NextBytes(noise);
                UsbFingerprint.FromBlob(noise);
                UsbFingerprint.Compute(DeviceDescriptor(), new List<byte[]> { noise });
            }
        }

        // ---------- the trust entry ----------

        [Fact]
        public void Trusting_a_device_remembers_its_look()
        {
            TrustEntry device = TrustEntry.ForDevice(Keyboard(RealLook));
            TrustEntry model = TrustEntry.ForModel(Keyboard(RealLook));
            Assert.Equal(new[] { RealLook }, device.Looks);
            Assert.Equal(new[] { RealLook }, model.Looks);
            Assert.True(device.HasLook());
            Assert.False(device.WantsLook());

            // A device whose descriptors could not be read is trusted without one, and gets it later.
            TrustEntry blind = TrustEntry.ForDevice(Keyboard(""));
            Assert.Empty(blind.Looks);
            Assert.True(blind.WantsLook());
        }

        [Fact]
        public void An_entry_covers_the_device_it_was_made_from_and_not_one_that_looks_different()
        {
            TrustEntry entry = TrustEntry.ForModel(Keyboard(RealLook));
            Assert.True(entry.Covers(Keyboard(RealLook)));
            Assert.False(entry.Covers(Keyboard(CopyLook)));
            Assert.True(entry.CoversFunctions(Keyboard(CopyLook)));
            Assert.False(entry.CoversLook(Keyboard(CopyLook)));
        }

        [Fact]
        public void Without_a_look_on_one_side_there_is_nothing_to_compare()
        {
            // The device could not be read.
            Assert.True(TrustEntry.ForModel(Keyboard(RealLook)).Covers(Keyboard("")));
            // The entry was made by hand, or by an earlier version.
            TrustEntry.TryParse(TrustKind.Model, "1A2C:2D23", null, out TrustEntry typed, out _);
            Assert.True(typed.Covers(Keyboard(CopyLook)));
            Assert.False(typed.WantsLook());
            // The entry only has a look in a form a later version made.
            TrustEntry later = TrustEntry.ForModel(Keyboard(""));
            later.Looks.Add("Z9-00112233445566778899AABBCCDDEEFF");
            Assert.True(later.Covers(Keyboard(CopyLook)));
            Assert.True(later.WantsLook());
        }

        [Fact]
        public void A_whole_vendor_and_a_device_that_was_only_let_in_never_get_a_look()
        {
            Assert.False(new TrustEntry { Kind = TrustKind.Vendor, Id = "VID_1A2C", Functions = { "03" } }.WantsLook());
            TrustEntry letIn = TrustEntry.ForDevice(Keyboard(""));
            letIn.LetIn = true;
            Assert.False(letIn.WantsLook());
        }

        [Fact]
        public void Trusting_a_device_again_adds_its_look_to_the_entry()
        {
            var policy = new Policy();
            Assert.True(policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook))));
            Assert.False(policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook))));

            // A second keyboard of the model, from another production run.
            string second = Look(DeviceDescriptor(version: 0x0120), KeyboardConfiguration());
            Assert.False(policy.IsTrusted(Keyboard(second)));
            Assert.True(policy.AddTrust(TrustEntry.ForModel(Keyboard(second))));
            Assert.Single(policy.Trusted);
            Assert.Equal(new[] { RealLook, second }, policy.Trusted[0].Looks);
            Assert.True(policy.IsTrusted(Keyboard(second)));
            Assert.True(policy.IsTrusted(Keyboard(RealLook)));
            Assert.False(policy.IsTrusted(Keyboard(CopyLook)));
        }

        [Fact]
        public void Trusting_a_device_again_adds_a_function_it_has_grown()
        {
            var policy = new Policy();
            policy.AddTrust(TrustEntry.ForDevice(Devices.Stick()));
            UsbDevice grown = Devices.Stick();
            grown.Functions.Add("03");
            grown.Kinds |= DeviceKinds.Input;
            Assert.False(policy.IsTrusted(grown));
            Assert.True(policy.AddTrust(TrustEntry.ForDevice(grown)));
            Assert.True(policy.IsTrusted(grown));
            Assert.Equal(new[] { "08", "03" }, policy.Trusted.Single().Functions);
        }

        [Fact]
        public void An_entry_made_by_hand_stays_as_wide_as_it_was()
        {
            var policy = new Policy();
            TrustEntry.TryParse(TrustKind.Model, "1A2C:2D23", null, out TrustEntry typed, out _);
            policy.AddTrust(typed);
            Assert.False(policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook))));
            Assert.Empty(policy.Trusted.Single().Looks);
            Assert.Empty(policy.Trusted.Single().Functions);
            Assert.True(policy.IsTrusted(Keyboard(CopyLook)));
        }

        [Fact]
        public void An_entry_holds_a_limited_number_of_looks()
        {
            var policy = new Policy();
            policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
            for (int i = 0; i < 40; i++)
            {
                policy.AddTrust(TrustEntry.ForModel(Keyboard(Look(DeviceDescriptor(version: (ushort)(0x0200 + i)), KeyboardConfiguration()))));
            }
            Assert.Equal(TrustEntry.MaxLooks, policy.Trusted.Single().Looks.Count);
        }

        [Fact]
        public void Looks_are_saved_with_the_policy_and_read_back()
        {
            var policy = new Policy { Armed = true };
            TrustEntry entry = TrustEntry.ForModel(Keyboard(RealLook));
            entry.Looks.Add("Z9-00112233445566778899AABBCCDDEEFF");
            policy.AddTrust(entry);
            policy.AddTrust(TrustEntry.ForDevice(Devices.Stick()));

            Policy back = Policy.FromJson(policy.ToJson());
            Assert.Equal(policy.ToJson(), back.ToJson());
            Assert.Equal(new[] { RealLook, "Z9-00112233445566778899AABBCCDDEEFF" }, back.Trusted[0].Looks);
            Assert.Empty(back.Trusted[1].Looks);
            Assert.DoesNotContain("looks", TrustEntry.ForDevice(Devices.Stick()).Looks);
            Assert.Equal(policy.ToJson(), policy.Clone().ToJson());

            // A policy from an earlier version has no looks and reads as before.
            string old = policy.ToJson().Replace("\"looks\"", "\"somethingElse\"");
            Assert.All(Policy.FromJson(old).Trusted, e => Assert.Empty(e.Looks));
        }

        [Fact]
        public void A_policy_with_too_many_or_too_long_looks_is_cut_down_when_it_is_read()
        {
            var policy = new Policy();
            TrustEntry entry = TrustEntry.ForModel(Keyboard(RealLook));
            for (int i = 0; i < 100; i++) entry.Looks.Add("A1-" + i.ToString("X32"));
            entry.Looks.Add(new string('F', 5000));
            policy.Trusted.Add(entry);
            Policy back = Policy.FromJson(policy.ToJson());
            Assert.Equal(TrustEntry.MaxLooks, back.Trusted.Single().Looks.Count);
            Assert.All(back.Trusted.Single().Looks, look => Assert.True(look.Length <= 80));
        }

        // ---------- the decision ----------

        [Fact]
        public void A_copy_of_a_trusted_keyboard_waits_for_approval()
        {
            Policy policy = ApproveNew();
            policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));

            Decision real = Judge(policy, Keyboard(RealLook));
            Assert.Equal(Reason.Trusted, real.Reason);
            Assert.False(real.Lookalike);

            Decision copy = Judge(policy, Keyboard(CopyLook));
            Assert.True(copy.IsBlock);
            Assert.Equal(Reason.InputWaiting, copy.Reason);
            Assert.True(copy.Lookalike);
            Assert.NotNull(copy.Outgrown);
            Assert.Contains("does not look like that device", PolicyEngine.BlockReason(copy));
            string explained = PolicyEngine.Explain(copy, policy);
            Assert.StartsWith("Waiting for approval. It reports the name and number of a trusted device", explained);
            Assert.Contains("A copy made with an attack tool looks like this", explained);
        }

        [Fact]
        public void A_copy_of_a_trusted_device_is_blocked_under_the_other_rules_too()
        {
            var policy = new Policy { Armed = true, Pnp = PnpMode.Block, Input = InputRule.Trusted };
            policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
            Decision copy = Judge(policy, Keyboard(CopyLook));
            Assert.Equal(Reason.PnpBlocked, copy.Reason);
            Assert.True(copy.Lookalike);
            Assert.StartsWith("Blocked. It reports the name and number of a trusted device", PolicyEngine.Explain(copy, policy));
        }

        [Fact]
        public void Where_no_rule_stops_keyboards_the_copy_works_but_not_as_the_trusted_device()
        {
            foreach (Policy policy in new[]
                     {
                         new Policy { Armed = true },
                         new Policy { Armed = true, Pnp = PnpMode.Block, Input = InputRule.Always }
                     })
            {
                policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
                Decision copy = Judge(policy, Keyboard(CopyLook));
                Assert.Equal(Verdict.Allow, copy.Verdict);
                Assert.NotEqual(Reason.Trusted, copy.Reason);
                Assert.True(copy.Lookalike);
            }
            var open = new Policy { Armed = true };
            open.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
            Assert.Contains("not as the trusted device it names", PolicyEngine.Explain(Judge(open, Keyboard(CopyLook)), open));
        }

        [Fact]
        public void A_device_that_changed_what_it_does_is_told_apart_from_one_that_looks_different()
        {
            Policy policy = ApproveNew();
            policy.AddTrust(TrustEntry.ForDevice(Devices.Stick()));
            UsbDevice grown = Devices.Stick();
            grown.Functions.Add("03");
            grown.Kinds |= DeviceKinds.Input;
            Decision decision = Judge(policy, grown);
            Assert.NotNull(decision.Outgrown);
            Assert.False(decision.Lookalike);
            Assert.Contains("now has a function it did not have", PolicyEngine.Explain(decision, policy));
            Assert.Contains("Trust it again if you expect that", PolicyEngine.Explain(decision, policy));
        }

        [Fact]
        public void A_trusted_device_waits_a_moment_for_its_descriptors_before_it_is_let_through()
        {
            Policy policy = ApproveNew();
            policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
            UsbDevice unread = Keyboard("");

            Assert.Equal(Verdict.Pending, Judge(policy, unread, TimeSpan.Zero).Verdict);
            Assert.Equal(Verdict.Pending, Judge(policy, unread, TimeSpan.FromSeconds(2)).Verdict);
            // The hub never answered. Name, number and functions decide, as they did before.
            Assert.Equal(Reason.Trusted, Judge(policy, unread, PolicyEngine.IdentifyGrace).Reason);

            // No waiting where nothing could be blocked anyway, and none for an entry without a look.
            var open = new Policy { Armed = true };
            open.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
            Assert.Equal(Reason.Trusted, Judge(open, unread, TimeSpan.Zero).Reason);
            Policy plain = ApproveNew();
            plain.AddTrust(TrustEntry.ForModel(Keyboard("")));
            Assert.Equal(Reason.Trusted, Judge(plain, unread, TimeSpan.Zero).Reason);
        }

        [Fact]
        public void A_disarmed_policy_blocks_no_copy()
        {
            var policy = new Policy { Input = InputRule.Approve };
            policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
            Decision copy = Judge(policy, Keyboard(CopyLook));
            Assert.Equal(Reason.Disarmed, copy.Reason);
            Assert.False(copy.Lookalike);
        }

        [Fact]
        public void The_event_has_a_number_of_its_own()
        {
            Assert.Equal(2103, EventIds.For(EventTypes.Lookalike));
            Assert.Equal(EventLevel.Warning, EventIds.LevelFor(EventTypes.Lookalike));
        }

        // ---------- import ----------

        [Fact]
        public void A_policy_file_carries_the_looks_to_the_next_computer()
        {
            var policy = new Policy { Armed = true, Input = InputRule.Approve };
            policy.AddTrust(TrustEntry.ForModel(Keyboard(RealLook)));
            byte[] file = PolicyFile.Seal(policy, "nine green lanterns", DateTime.UtcNow, 1000);
            Policy back = PolicyFile.Open(file, "nine green lanterns").Policy;
            Assert.Equal(new[] { RealLook }, back.Trusted.Single().Looks);
            Assert.True(Judge(back, Keyboard(CopyLook)).Lookalike);
        }
    }
}
