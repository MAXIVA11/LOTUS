using System;
using System.Collections.Generic;
using System.IO;
using Lotus.Core;

namespace Lotus.Guard
{
    /// <summary>
    /// "LotusGuard --export" and "LotusGuard --import": the policy as a file,
    /// for a second computer or for safekeeping. The app does the same from its
    /// Trusted page. These are for scripts and for setting up many computers.
    /// </summary>
    internal static class PolicyFileCommands
    {
        public static int Run(bool export, string[] args)
        {
            string path = null, passphraseFile = null;
            bool trustedOnly = false, exact = false, yes = false, dev = false;
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "--trusted-only": trustedOnly = true; break;
                    case "--exact": exact = true; break;
                    case "--yes":
                    case "-y": yes = true; break;
                    case "--dev": dev = true; break;
                    case "--passphrase-file" when i + 1 < args.Length: passphraseFile = args[++i]; break;
                    default:
                        if (path != null || args[i].StartsWith("--", StringComparison.Ordinal))
                        {
                            Console.WriteLine("\"" + args[i] + "\" is not understood. Run LotusGuard without arguments for help.");
                            return 2;
                        }
                        path = args[i];
                        break;
                }
            }
            if (path == null)
            {
                Console.WriteLine("Name the file: LotusGuard " + (export ? "--export" : "--import") + " <file>");
                return 2;
            }

            GuardClient client = dev ? new GuardClient(GuardProtocol.DevPipeName, false) : new GuardClient();
            return export
                ? Export(client, path, passphraseFile)
                : Import(client, path, passphraseFile, trustedOnly, !exact, yes);
        }

        private static int Export(GuardClient client, string path, string passphraseFile)
        {
            if (!ReadPolicy(client, out Policy policy)) return 1;

            string passphrase;
            if (passphraseFile != null)
            {
                passphrase = PassphrasePrompt.FromFile(passphraseFile);
            }
            else
            {
                passphrase = PassphrasePrompt.Read("Passphrase for the file: ");
                // Typed blind, so it is asked for twice. A typing mistake would lock the file for good.
                if (!Console.IsInputRedirected && passphrase != PassphrasePrompt.Read("The same passphrase again: "))
                {
                    Console.WriteLine("The two passphrases are not the same. Nothing was written.");
                    return 2;
                }
            }
            string problem = PolicyFile.CheckPassphrase(passphrase);
            if (problem != null)
            {
                Console.WriteLine(problem + " Nothing was written.");
                return 2;
            }

            DateTime now = DateTime.UtcNow;
            File.WriteAllBytes(path, PolicyFile.Seal(policy, passphrase, now));
            int entries = PolicyFile.ForExport(policy, now).Trusted.Count;
            Console.WriteLine("The policy was written to " + Path.GetFullPath(path) + ".");
            Console.WriteLine(entries == 1 ? "It holds one trusted entry." : "It holds " + entries + " trusted entries.");
            Console.WriteLine("Keep the passphrase. Without it the file cannot be opened.");
            return 0;
        }

        private static int Import(GuardClient client, string path, string passphraseFile, bool trustedOnly,
            bool keepInput, bool yes)
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                Console.WriteLine("There is no file " + info.FullName + ".");
                return 1;
            }
            if (info.Length > PolicyFile.MaxFileBytes)
            {
                Console.WriteLine("The file is far too large to be a LOTUS policy file.");
                return 1;
            }
            byte[] bytes = File.ReadAllBytes(path);
            if (!PolicyFile.LooksLikePolicyFile(bytes))
            {
                Console.WriteLine("This is not a LOTUS policy file.");
                return 1;
            }

            string passphrase = passphraseFile != null
                ? PassphrasePrompt.FromFile(passphraseFile)
                : PassphrasePrompt.Read("Passphrase of the file: ");
            PolicyFileContent file;
            try
            {
                file = PolicyFile.Open(bytes, passphrase ?? "");
            }
            catch (FormatException ex)
            {
                Console.WriteLine(ex.Message);
                return 1;
            }

            if (!ReadPolicy(client, out Policy current)) return 1;
            ImportPlan plan = PolicyImport.Plan(current, file.Policy, trustedOnly, keepInput, DeviceScanner.Scan());
            foreach (string line in PolicyImport.Describe(plan, file, trustedOnly)) Console.WriteLine(line);
            if (!plan.Changes) return 0;

            if (plan.KeptWorking.Count > 0)
            {
                Console.WriteLine(plan.KeptWorking.Count == 1
                    ? "This keyboard or mouse works right now. It is put on the trusted list, so it keeps working:"
                    : "These keyboards and mice work right now. They are put on the trusted list, so they keep working:");
                foreach (TrustEntry entry in plan.KeptWorking) Console.WriteLine("  " + entry.Name);
            }
            if (plan.SwitchedOff.Count > 0)
            {
                Console.WriteLine(plan.SwitchedOff.Count == 1
                    ? "This device works right now and will be switched off:"
                    : "These devices work right now and will be switched off:");
                foreach (UsbDevice device in plan.SwitchedOff) Console.WriteLine("  " + device.Name);
            }

            if (!yes)
            {
                if (Console.IsInputRedirected)
                {
                    Console.WriteLine("Nothing was changed. Add --yes to apply it from a script.");
                    return 2;
                }
                Console.Write("Apply it? Type yes: ");
                string answer = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
                if (answer != "yes" && answer != "y")
                {
                    Console.WriteLine("Nothing was changed.");
                    return 0;
                }
            }

            GuardReply applied = client.Apply(plan.Next.ToJson());
            if (!applied.Ok)
            {
                Console.WriteLine("LOTUS Guard refused. " + applied.Message);
                return 1;
            }
            Console.WriteLine("The policy from the file is in force.");
            return 0;
        }

        private static bool ReadPolicy(GuardClient client, out Policy policy)
        {
            policy = null;
            GuardReply state = client.Read();
            if (!state.Ok)
            {
                Console.WriteLine(state.Lockdown
                    ? "LOTUS is locked down. Run LOTUS-Setup again to reset it."
                    : "LOTUS Guard refused. " + state.Message);
                return false;
            }
            if (state.Lockdown)
            {
                Console.WriteLine("LOTUS is locked down. Run LOTUS-Setup again to reset it.");
                return false;
            }
            try
            {
                policy = state.ReadPolicy() ?? new Policy();
                return true;
            }
            catch (FormatException ex)
            {
                Console.WriteLine("The policy could not be read. " + ex.Message);
                return false;
            }
        }
    }
}
