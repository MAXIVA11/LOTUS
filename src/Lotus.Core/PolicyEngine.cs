using System;

namespace Lotus.Core
{
    public enum Verdict
    {
        Allow,
        Block,
        /// <summary>The device was plugged in a moment ago and has not said what it is yet.</summary>
        Pending
    }

    public enum Reason
    {
        /// <summary>LOTUS is disarmed.</summary>
        Disarmed,
        /// <summary>Windows runs from this device.</summary>
        SystemDisk,
        /// <summary>The device is on the trusted list.</summary>
        Trusted,
        /// <summary>No rule in the policy applies to this device.</summary>
        PolicyAllows,
        /// <summary>The device is part of the computer itself.</summary>
        BuiltIn,
        /// <summary>The device is a keyboard or mouse and the policy keeps those working.</summary>
        InputAllowed,
        /// <summary>Removable storage is blocked.</summary>
        StorageBlocked,
        /// <summary>Untrusted USB devices are blocked.</summary>
        PnpBlocked,
        /// <summary>The device is a keyboard, mouse or other input device that nobody has approved yet.</summary>
        InputWaiting,
        /// <summary>The device was plugged in while nobody was at the computer, and nobody has decided about it yet.</summary>
        HeldWhileLocked,
        /// <summary>Waiting for the device to list its functions.</summary>
        Identifying
    }

    public sealed class Decision
    {
        public Verdict Verdict;
        public Reason Reason;
        /// <summary>The trust entry that matched, when Reason is Trusted.</summary>
        public TrustEntry Trust;
        /// <summary>
        /// A trust entry that names this device but does not cover it, because the
        /// device now has a function it did not have when it was trusted, or
        /// because it does not look like the device that was trusted.
        /// </summary>
        public TrustEntry Outgrown;
        /// <summary>
        /// True when the entry in Outgrown fails on the look alone: the device
        /// reports the name and number of a trusted device and does nothing new,
        /// but the rest of what it reports is different. A copy made with an
        /// attack tool looks like this.
        /// </summary>
        public bool Lookalike;

        public bool IsBlock => Verdict == Verdict.Block;

        public static Decision Allow(Reason reason, TrustEntry trust = null)
        {
            return new Decision { Verdict = Verdict.Allow, Reason = reason, Trust = trust };
        }

        public static Decision Block(Reason reason)
        {
            return new Decision { Verdict = Verdict.Block, Reason = reason };
        }

        public static Decision Pending()
        {
            return new Decision { Verdict = Verdict.Pending, Reason = Reason.Identifying };
        }
    }

    /// <summary>
    /// Decides what happens to one USB device under a policy. It has no side effects
    /// and reads nothing from the system, so the service, the app and the tests all
    /// get the same answer for the same input.
    /// </summary>
    public static class PolicyEngine
    {
        /// <summary>
        /// How long a freshly plugged composite device may take to list its
        /// interfaces before LOTUS stops waiting and treats it as an unknown device.
        /// </summary>
        public static readonly TimeSpan IdentifyGrace = TimeSpan.FromSeconds(3);

        /// <param name="seenFor">How long the device has been connected.</param>
        public static Decision Evaluate(Policy policy, UsbDevice device, TimeSpan seenFor)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            if (device == null) throw new ArgumentNullException(nameof(device));

            if (!policy.Armed) return Decision.Allow(Reason.Disarmed);

            // Never touch the disk Windows is running from.
            if (device.IsSystemDisk) return Decision.Allow(Reason.SystemDisk);

            bool storageBlocked = policy.Storage == StorageMode.Block;
            bool pnpBlocked = policy.Pnp == PnpMode.Block;
            bool approveInput = policy.ApproveInput;

            TrustEntry trust = policy.FindTrust(device, out TrustEntry outgrown);
            if (trust != null)
            {
                // An entry that records what the device did can only be checked once the
                // device has said what it does now. Until then, wait instead of assuming.
                // The same goes for an entry that records a look, for as long as the
                // device's descriptors have not been read.
                bool unchecked_ = (trust.Functions.Count > 0 && !device.FunctionsKnown) ||
                                  (trust.HasLook() && !device.IsHub && device.Fingerprint.Length == 0);
                if (unchecked_ && seenFor < IdentifyGrace && (storageBlocked || pnpBlocked || approveInput))
                {
                    return Decision.Pending();
                }
                return Decision.Allow(Reason.Trusted, trust);
            }

            Decision decision = !storageBlocked && !pnpBlocked && !approveInput
                ? Decision.Allow(Reason.PolicyAllows)
                : Judge(policy, device, seenFor, storageBlocked, pnpBlocked);
            decision.Outgrown = outgrown;
            decision.Lookalike = outgrown != null && outgrown.CoversFunctions(device) && !outgrown.CoversLook(device);
            return decision;
        }

        private static Decision Judge(Policy policy, UsbDevice device, TimeSpan seenFor, bool storageBlocked,
            bool pnpBlocked)
        {
            DeviceKinds kinds = device.Kinds;
            if (!device.FunctionsKnown)
            {
                // With both rules on and no exception for keyboards, every answer the
                // device could give ends in a block. There is nothing to wait for.
                if (storageBlocked && pnpBlocked && !policy.AllowInput && !device.BuiltIn)
                {
                    return Decision.Block(Reason.PnpBlocked);
                }
                if (seenFor < IdentifyGrace) return Decision.Pending();
                // It never told us what it is. Treat it as an unknown device.
                kinds = DeviceKinds.Other;
            }
            if (kinds == DeviceKinds.None) kinds = DeviceKinds.Other;

            bool hasStorage = (kinds & (DeviceKinds.Storage | DeviceKinds.Portable)) != 0;
            if (hasStorage && storageBlocked) return Decision.Block(Reason.StorageBlocked);

            // Anything that can act as a keyboard or mouse waits for approval, also
            // when it is something else as well: a headset with buttons can type too.
            // What is built into the computer was not plugged in by anyone.
            if (policy.ApproveInput && (kinds & DeviceKinds.Input) != 0 && !device.BuiltIn)
            {
                return Decision.Block(Reason.InputWaiting);
            }

            if (pnpBlocked)
            {
                DeviceKinds other = kinds & ~(DeviceKinds.Storage | DeviceKinds.Portable);
                if (other != DeviceKinds.None)
                {
                    if (device.BuiltIn) return Decision.Allow(Reason.BuiltIn);
                    if (policy.AllowInput && other == DeviceKinds.Input) return Decision.Allow(Reason.InputAllowed);
                    return Decision.Block(Reason.PnpBlocked);
                }
            }

            return Decision.Allow(Reason.PolicyAllows);
        }

        /// <summary>The rule behind a block, worded to follow "because", for a full decision.</summary>
        public static string BlockReason(Decision decision)
        {
            string rule = BlockReason(decision.Reason);
            if (decision.Outgrown == null) return rule;
            return decision.Lookalike
                ? rule + ". It reports the name and number of a trusted device, but it does not look like that device"
                : rule + ". It is on the trusted list, but it now has a function it did not have when it was trusted";
        }

        /// <summary>
        /// What to tell someone about a device that carries the name and number of
        /// a trusted device and looks different.
        /// </summary>
        public const string LookalikeAdvice =
            "It reports the name and number of a trusted device, but the rest of what it reports is different. " +
            "A copy made with an attack tool looks like this. Trust it again only if you know why it changed, " +
            "for example after a firmware update.";

        /// <summary>How a log line says why a device is held. The notifier looks for these words.</summary>
        public const string HeldPhrase = "it was plugged in while nobody was at this computer";

        /// <summary>
        /// True for a decision the rule about a locked computer can turn into a
        /// hold: the policy lets the device work, and not because someone trusted
        /// it, because it is part of the computer, or because the system runs from it.
        /// </summary>
        public static bool CanBeHeld(Policy policy, Decision decision)
        {
            return policy != null && policy.Armed && policy.HoldWhileLocked && decision != null &&
                   decision.Verdict == Verdict.Allow &&
                   (decision.Reason == Reason.PolicyAllows || decision.Reason == Reason.InputAllowed);
        }

        /// <summary>The decision for a device that is held, with what was known about it kept.</summary>
        public static Decision Held(Decision allowed)
        {
            Decision held = Decision.Block(Reason.HeldWhileLocked);
            held.Outgrown = allowed?.Outgrown;
            held.Lookalike = allowed != null && allowed.Lookalike;
            return held;
        }

        /// <summary>The rule behind a block, worded to follow "because".</summary>
        public static string BlockReason(Reason reason)
        {
            switch (reason)
            {
                case Reason.StorageBlocked:
                    return "removable storage is blocked and this device is not trusted";
                case Reason.InputWaiting:
                    return "it can act as a keyboard or mouse and nobody has approved it yet";
                case Reason.HeldWhileLocked:
                    return HeldPhrase;
                default:
                    return "only trusted USB devices are allowed";
            }
        }

        /// <summary>One sentence that explains a decision to the person looking at the device.</summary>
        public static string Explain(Decision decision, Policy policy)
        {
            switch (decision.Reason)
            {
                case Reason.Disarmed:
                    return "LOTUS is disarmed, so nothing is blocked.";
                case Reason.SystemDisk:
                    return SystemWords.SystemDisk;
                case Reason.Trusted:
                    if (decision.Trust != null && decision.Trust.LetIn)
                    {
                        return "Let in without approval, because no other keyboard or mouse was working. " +
                               "Approve it to keep it, or it waits again once an approved one works.";
                    }
                    if (decision.Trust != null && decision.Trust.Kind == TrustKind.Vendor)
                    {
                        return "Trusted. Every device from this vendor is allowed.";
                    }
                    return decision.Trust != null && decision.Trust.Kind == TrustKind.Model
                        ? "Trusted. Every device of this model is allowed."
                        : "Trusted. This exact device is allowed.";
                case Reason.BuiltIn:
                    return "Built into this computer, so the USB device rule leaves it alone.";
                case Reason.InputAllowed:
                    return "Allowed because the policy keeps keyboards and mice working.";
                case Reason.InputWaiting:
                    if (decision.Lookalike) return "Waiting for approval. " + LookalikeAdvice;
                    if (decision.Outgrown != null)
                    {
                        return "Waiting for approval. It is on the trusted list, but it now has a function it did " +
                               "not have when it was trusted. Trust it again if you expect that.";
                    }
                    return "Waiting for approval, because " + BlockReason(decision.Reason) + ". Trust it to let it work.";
                case Reason.HeldWhileLocked:
                    return (decision.Lookalike ? "Waiting. " + LookalikeAdvice + " It was also plugged in while nobody was at this computer. "
                               : "Waiting, because it was plugged in while nobody was at this computer. ") +
                           "Trust it to let it work, or unplug it and plug it in again.";
                case Reason.StorageBlocked:
                case Reason.PnpBlocked:
                    if (decision.Lookalike) return "Blocked. " + LookalikeAdvice;
                    if (decision.Outgrown != null)
                    {
                        return "Blocked. It is on the trusted list, but it now has a function it did not have " +
                               "when it was trusted. Trust it again if you expect that.";
                    }
                    return "Blocked because " + BlockReason(decision.Reason) + ".";
                case Reason.Identifying:
                    return "Just plugged in. Waiting for the device to say what it is.";
                default:
                    if (decision.Lookalike && decision.Verdict == Verdict.Allow)
                    {
                        // No rule stops it, so it works. It is still worth saying that the trust does not count.
                        return "Allowed by the policy, but not as the trusted device it names. " + LookalikeAdvice;
                    }
                    if (policy != null && policy.Storage == StorageMode.ReadOnly)
                    {
                        return "Allowed. Removable storage is read-only.";
                    }
                    return "Allowed by the policy.";
            }
        }
    }
}
