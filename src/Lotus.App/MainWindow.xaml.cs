using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Lotus.App.Backend;
using Lotus.Core;

namespace Lotus.App
{
    public partial class MainWindow : Window
    {
        private readonly IAppBackend backend;
        private readonly MainViewModel vm;
        private readonly DispatcherTimer timer;
        private bool reading;
        private TaskCompletionSource<bool> overlayResult;

        public MainWindow(IAppBackend backend)
        {
            this.backend = backend;
            vm = new MainViewModel(backend);
            DataContext = vm;
            InitializeComponent();
            ShowCustomHint();
            ShowTermHint();

            OpenLogButton.Visibility = backend.LogFolder == null ? Visibility.Collapsed : Visibility.Visible;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            timer.Tick += (s, e) => Refresh();
            Loaded += (s, e) =>
            {
                Refresh();
                timer.Start();
            };
            Closed += (s, e) => timer.Stop();
            StateChanged += (s, e) => OnWindowStateChanged();
            PreviewKeyDown += OnPreviewKeyDown;
        }

        public MainViewModel ViewModel => vm;

        // ---------- data ----------

        /// <summary>Reads the current state off the UI thread and shows it.</summary>
        public async void Refresh()
        {
            if (reading) return;
            reading = true;
            try
            {
                AppSnapshot snapshot = await Task.Run(() => backend.Read());
                vm.ApplySnapshot(snapshot);
                UpdateDemoButton();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Refresh failed: " + ex);
            }
            finally
            {
                reading = false;
            }
        }

        /// <summary>Reads the state right now, on the calling thread. Used for screenshots.</summary>
        public void RefreshNow()
        {
            vm.ApplySnapshot(backend.Read());
            UpdateDemoButton();
        }

        private void UpdateDemoButton()
        {
            if (backend is DemoBackend demo)
            {
                DemoPlug.Content = demo.StickPlugged ? "UNPLUG THE FLASH DRIVE" : "PLUG IN A FLASH DRIVE";
            }
        }

        // ---------- window chrome ----------

        private void OnMinimize(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void OnMaximize(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void OnClose(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnWindowStateChanged()
        {
            // A maximized borderless window hangs over the screen edge by the resize border.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            MaxButton.Content = WindowState == WindowState.Maximized ? "" : "";
            MaxButton.ToolTip = WindowState == WindowState.Maximized ? "Restore" : "Maximize";
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (FileOverlay.Visibility == Visibility.Visible)
            {
                if (e.Key == Key.Escape)
                {
                    CloseFileOverlay(false);
                    e.Handled = true;
                }
                return;
            }
            if (Overlay.Visibility != Visibility.Visible) return;
            if (e.Key == Key.Escape)
            {
                CloseOverlay(false);
                e.Handled = true;
            }
        }

        // ---------- navigation ----------

        private void OnNavigate(object sender, RoutedEventArgs e)
        {
            if (PageControl == null || PageAbout == null) return; // still loading
            Show(PageControl, sender == NavControl);
            Show(PageDevices, sender == NavDevices);
            Show(PageTrusted, sender == NavTrusted);
            Show(PageActivity, sender == NavActivity);
            Show(PageAbout, sender == NavAbout);
        }

        private static void Show(UIElement page, bool visible)
        {
            page.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Switches to a page by name: control, devices, trusted, activity or about.</summary>
        public void GoTo(string page)
        {
            switch (page)
            {
                case "devices": NavDevices.IsChecked = true; break;
                case "trusted": NavTrusted.IsChecked = true; break;
                case "activity": NavActivity.IsChecked = true; break;
                case "about": NavAbout.IsChecked = true; break;
                default: NavControl.IsChecked = true; break;
            }
        }

        // ---------- control page ----------

        private void OnDiscard(object sender, RoutedEventArgs e)
        {
            vm.Discard();
        }

        private async void OnApply(object sender, RoutedEventArgs e)
        {
            ApplyPlan plan = vm.PlanApply();
            bool confirmed = await Confirm(plan.Confirm);
            if (!confirmed) return;
            bool trust = plan.TrustCandidates.Count > 0 && OverlayCheck.IsChecked == true;
            await Save(vm.Finish(plan, trust), true);
        }

        private void OnStartGuard(object sender, RoutedEventArgs e)
        {
            string error = backend.StartGuard();
            if (error != null)
            {
                ShowMessage("GUARD DID NOT START", error);
            }
            Refresh();
        }

        // ---------- devices and trust ----------

        private void OnTrustDevice(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is DeviceRow row)
            {
                _ = Save(vm.WithTrust(row, TrustKind.Device), false);
            }
        }

        private void OnTrustModel(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is DeviceRow row)
            {
                _ = Save(vm.WithTrust(row, TrustKind.Model), false);
            }
        }

        // ---------- adding a trust entry by hand ----------

        private TrustKind CustomKind()
        {
            if (CustomVendor.IsChecked == true) return TrustKind.Vendor;
            return CustomModel.IsChecked == true ? TrustKind.Model : TrustKind.Device;
        }

        private void ShowCustomHint(string problem = null)
        {
            // Fires once while the window is still being put together.
            if (CustomHint == null) return;
            CustomHint.Text = problem ?? MainViewModel.CustomTrustHint(CustomKind());
            CustomHint.Foreground = (System.Windows.Media.Brush)FindResource(problem == null ? "B.Dim" : "B.Pink");
        }

        private void OnCustomKind(object sender, RoutedEventArgs e)
        {
            ShowCustomHint();
        }

        private void OnCustomTyped(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            ShowCustomHint();
        }

        private void OnCustomKey(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            OnAddCustomTrust(sender, null);
        }

        private async void OnAddCustomTrust(object sender, RoutedEventArgs e)
        {
            if (!TrustEntry.TryParse(CustomKind(), CustomId.Text, CustomName.Text, out TrustEntry entry, out string problem))
            {
                ShowCustomHint(problem);
                return;
            }
            Policy next = vm.WithCustomTrust(entry, !string.IsNullOrWhiteSpace(CustomName.Text));
            if (next == null)
            {
                ShowCustomHint("That is on the trusted list already.");
                return;
            }
            CustomAdd.IsEnabled = false;
            try
            {
                if (!await Save(next, false)) return;
                CustomId.Text = "";
                CustomName.Text = "";
                ShowCustomHint();
            }
            finally
            {
                CustomAdd.IsEnabled = true;
            }
        }

        // ---------- trust that ends ----------

        private void ShowTermHint(string problem = null)
        {
            if (TermHint == null) return;
            TermHint.Text = problem ?? MainViewModel.TermHint;
            TermHint.Foreground = (System.Windows.Media.Brush)FindResource(problem == null ? "B.Dim" : "B.Pink");
        }

        private async void OnTrustTermKey(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Enter) return;
            e.Handled = true;
            var box = sender as System.Windows.Controls.TextBox;
            if (!(box?.DataContext is TrustRow row)) return;
            if (!TrustEntry.TryParseTerm(box.Text, DateTime.UtcNow, out DateTime? until, out string problem))
            {
                ShowTermHint(problem);
                return;
            }
            ShowTermHint();
            Policy next = vm.WithTerm(row.Kind, row.Id, until);
            if (next == null)
            {
                // Nothing to change. Show the time the way LOTUS writes it.
                box.Text = row.Until ?? "";
                return;
            }
            box.IsEnabled = false;
            try
            {
                await Save(next, false);
            }
            finally
            {
                box.IsEnabled = true;
            }
        }

        private async void OnUntrustDevice(object sender, RoutedEventArgs e)
        {
            if (!((sender as FrameworkElement)?.DataContext is DeviceRow row)) return;
            // A device can be covered by a device entry and a model entry at once.
            foreach (TrustEntry entry in vm.TrustEntriesFor(row))
            {
                if (!await RemoveTrust(entry.Kind, entry.Id)) return;
            }
        }

        private async void OnRemoveTrust(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is TrustRow row)
            {
                await RemoveTrust(row.Kind, row.Id);
            }
        }

        private async Task<bool> RemoveTrust(TrustKind kind, string id)
        {
            ConfirmRequest confirm = vm.PlanUntrust(kind, id, out Policy next);
            if (confirm != null && !await Confirm(confirm)) return false;
            return await Save(next, false);
        }

        // ---------- the policy as a file ----------

        private TaskCompletionSource<bool> fileResult;
        /// <summary>Looks at what was typed when the dialog is confirmed. Returns what is wrong with it, or null.</summary>
        private Func<string, Task<string>> fileCheck;
        private bool fileBusy;

        private async void OnExportPolicy(object sender, RoutedEventArgs e)
        {
            string blocked = vm.WhyNoPolicyFile();
            if (blocked != null)
            {
                ShowMessage("EXPORT POLICY", blocked);
                return;
            }
            string passphrase = null;
            bool entered = await AskPassphrase(true, typed =>
            {
                string problem = PolicyFile.CheckPassphrase(typed);
                if (problem == null && typed != FilePassAgain.Password) problem = "The two passphrases are not the same.";
                if (problem == null) passphrase = typed;
                return Task.FromResult(problem);
            });
            if (!entered) return;

            string path = PickPolicyFile(true);
            if (path == null) return;
            Policy policy = vm.LivePolicy();
            try
            {
                DateTime now = DateTime.UtcNow;
                await Task.Run(() => System.IO.File.WriteAllBytes(path, PolicyFile.Seal(policy, passphrase, now)));
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException ||
                                       ex is NotSupportedException || ex is ArgumentException)
            {
                ShowMessage("THE POLICY WAS NOT EXPORTED", ex.Message);
                return;
            }
            ShowMessage("POLICY EXPORTED", "The policy and the trusted list are in " + path +
                                           ".\nKeep the passphrase. Without it the file cannot be opened.");
        }

        private async void OnImportPolicy(object sender, RoutedEventArgs e)
        {
            string blocked = vm.WhyNoPolicyFile();
            if (blocked != null)
            {
                ShowMessage("IMPORT POLICY", blocked);
                return;
            }
            string path = PickPolicyFile(false);
            if (path == null) return;

            byte[] bytes;
            try
            {
                if (new System.IO.FileInfo(path).Length > PolicyFile.MaxFileBytes)
                {
                    ShowMessage("IMPORT POLICY", "The file is far too large to be a LOTUS policy file.");
                    return;
                }
                bytes = System.IO.File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException ||
                                       ex is NotSupportedException || ex is ArgumentException)
            {
                ShowMessage("THE FILE COULD NOT BE READ", ex.Message);
                return;
            }
            if (!PolicyFile.LooksLikePolicyFile(bytes))
            {
                ShowMessage("IMPORT POLICY", "This is not a LOTUS policy file.");
                return;
            }

            PolicyFileContent content = null;
            bool opened = await AskPassphrase(false, async typed =>
            {
                try
                {
                    content = await Task.Run(() => PolicyFile.Open(bytes, typed));
                    return null;
                }
                catch (FormatException ex)
                {
                    return ex.Message;
                }
            });
            if (!opened || content == null) return;

            bool trustedOnly = FileTrustedOnly.IsChecked == true;
            ImportPlan plan = vm.PlanImport(content, trustedOnly, FileKeepInput.IsChecked == true);
            ConfirmRequest confirm = vm.ConfirmImport(plan, content, trustedOnly);
            if (!await Confirm(confirm) || !plan.Changes) return;
            await Save(plan.Next, true);
        }

        /// <summary>
        /// Asks where the file is, or where it should go. Null when the person
        /// backed out. The demo can be told the place in advance, so that it can
        /// be driven without a file dialog.
        /// </summary>
        private string PickPolicyFile(bool save)
        {
            if (backend.IsDemo)
            {
                string preset = Environment.GetEnvironmentVariable("LOTUS_DEMO_POLICY_FILE");
                if (!string.IsNullOrEmpty(preset)) return preset;
            }
            string filter = "LOTUS policy file|*" + PolicyFile.Extension + "|All files|*.*";
            Microsoft.Win32.FileDialog dialog = save
                ? (Microsoft.Win32.FileDialog)new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Export the LOTUS policy",
                    FileName = "lotus-policy" + PolicyFile.Extension,
                    OverwritePrompt = true
                }
                : new Microsoft.Win32.OpenFileDialog { Title = "Import a LOTUS policy", CheckFileExists = true };
            dialog.Filter = filter;
            dialog.DefaultExt = PolicyFile.Extension;
            dialog.AddExtension = true;
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        /// <summary>Shows the passphrase dialog. True once the check accepted what was typed.</summary>
        private Task<bool> AskPassphrase(bool export, Func<string, Task<string>> check)
        {
            fileResult?.TrySetResult(false);
            fileResult = new TaskCompletionSource<bool>();
            fileCheck = check;
            FillFileOverlay(export);
            Body.IsEnabled = false;
            FileOverlay.Visibility = Visibility.Visible;
            FilePass.Focus();
            return fileResult.Task;
        }

        /// <summary>Fills in the passphrase dialog without waiting for an answer. Also used for screenshots.</summary>
        public void FillFileOverlay(bool export)
        {
            FilePass.Clear();
            FilePassAgain.Clear();
            FileTitle.Text = export ? "EXPORT POLICY" : "IMPORT POLICY";
            FileIntro.Text = export
                ? "The policy and the trusted list go into one file, encrypted with a passphrase you choose. " +
                  "Use it to set up a second computer, or keep it as a copy."
                : "Enter the passphrase this file was exported with. You see what the import changes before anything is applied.";
            FileAgainPanel.Visibility = Visible(export);
            FileChoices.Visibility = Visible(!export);
            FileKeepInput.IsChecked = true;
            FileTrustedOnly.IsChecked = false;
            FileConfirm.Content = export ? "EXPORT" : "OPEN";
            ShowFileHint(null);
        }

        public void ShowFileOverlayForScreenshot(bool export)
        {
            FillFileOverlay(export);
            FileOverlay.Visibility = Visibility.Visible;
        }

        public void HideFileOverlay()
        {
            CloseFileOverlay(false);
        }

        private void ShowFileHint(string problem)
        {
            FileHint.Text = problem ?? (FileAgainPanel.Visibility == Visibility.Visible
                ? "At least " + PolicyFile.MinPassphrase + " characters. LOTUS does not keep the passphrase, and a file cannot be opened without it."
                : "");
            FileHint.Foreground = (System.Windows.Media.Brush)FindResource(problem == null ? "B.Dim" : "B.Pink");
            FileHint.Visibility = Visible(FileHint.Text.Length > 0);
        }

        private void OnFileTyped(object sender, RoutedEventArgs e)
        {
            if (!fileBusy) ShowFileHint(null);
        }

        private void OnFileKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            OnFileConfirm(sender, null);
        }

        private async void OnFileConfirm(object sender, RoutedEventArgs e)
        {
            if (fileBusy || fileCheck == null) return;
            fileBusy = true;
            FileConfirm.IsEnabled = false;
            try
            {
                // Opening a file takes a moment on purpose: the key is made slowly, so that guessing is slow too.
                string problem = await fileCheck(FilePass.Password);
                if (problem != null)
                {
                    ShowFileHint(problem);
                    FilePass.Focus();
                    return;
                }
            }
            finally
            {
                fileBusy = false;
                FileConfirm.IsEnabled = true;
            }
            CloseFileOverlay(true);
        }

        private void OnFileCancel(object sender, RoutedEventArgs e)
        {
            CloseFileOverlay(false);
        }

        private void CloseFileOverlay(bool result)
        {
            FileOverlay.Visibility = Visibility.Collapsed;
            FilePass.Clear();
            FilePassAgain.Clear();
            Body.IsEnabled = true;
            fileCheck = null;
            TaskCompletionSource<bool> pending = fileResult;
            fileResult = null;
            pending?.TrySetResult(result);
        }

        private void OnDemoPlug(object sender, RoutedEventArgs e)
        {
            if (backend is DemoBackend demo)
            {
                demo.ToggleStick();
                Refresh();
            }
        }

        private void OnOpenLogFolder(object sender, RoutedEventArgs e)
        {
            try
            {
                if (backend.LogFolder != null)
                {
                    // The full path, so nothing else called explorer.exe can be picked up.
                    string explorer = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    Process.Start(explorer, "\"" + backend.LogFolder + "\"");
                }
            }
            catch (Exception ex)
            {
                ShowMessage("COULD NOT OPEN THE FOLDER", ex.Message);
            }
        }

        /// <summary>Sends a policy to LOTUS Guard. Returns true once the policy is in force.</summary>
        private async Task<bool> Save(Policy next, bool followSettings)
        {
            if (next == null) return false;
            SaveResult result;
            try
            {
                result = await Task.Run(() => backend.SavePolicy(next));
            }
            catch (Exception ex)
            {
                ShowMessage("THE POLICY WAS NOT SAVED", ex.Message);
                return false;
            }

            if (result.Ok)
            {
                vm.Accepted(next, followSettings);
                Refresh();
                return true;
            }
            ShowMessage("THE POLICY WAS NOT SAVED", result.Message);
            Refresh();
            return false;
        }

        // ---------- confirmation overlay ----------

        public Task<bool> Confirm(ConfirmRequest request)
        {
            FillOverlay(request);
            OpenOverlay();
            return overlayResult.Task;
        }

        private void OpenOverlay()
        {
            // An earlier dialog that is still open counts as cancelled.
            overlayResult?.TrySetResult(false);
            overlayResult = new TaskCompletionSource<bool>();
            Body.IsEnabled = false; // keeps the keyboard out of the page behind the dialog
            Overlay.Visibility = Visibility.Visible;
            OverlayConfirm.Focus();
        }

        /// <summary>Fills in the dialog without waiting for an answer. Used for screenshots.</summary>
        public void FillOverlay(ConfirmRequest request)
        {
            OverlayTitle.Text = request.Title;
            OverlayIntro.Text = request.Intro;
            OverlayIntro.Visibility = Visible(request.Intro.Length > 0);

            OverlayOff.Visibility = Visible(request.Off.Count > 0);
            OverlayOffCaption.Text = request.OffCaption;
            OverlayOffList.ItemsSource = Shorten(request.Off);

            OverlayUntrusted.Visibility = Visible(request.Untrusted.Count > 0);
            OverlayUntrustedCaption.Text = request.UntrustedCaption;
            OverlayUntrustedList.ItemsSource = Shorten(request.Untrusted);
            OverlayCheck.Visibility = Visible(request.CheckText.Length > 0);
            OverlayCheckText.Text = request.CheckText;
            OverlayCheck.IsChecked = request.Checked;

            OverlayOn.Visibility = Visible(request.On.Count > 0);
            OverlayOnCaption.Text = request.OnCaption;
            OverlayOnList.ItemsSource = Shorten(request.On);

            OverlayWarning.Visibility = Visible(request.Warning.Length > 0);
            OverlayWarningText.Text = request.Warning;

            OverlayConfirm.Content = request.ConfirmText;
            OverlayConfirm.Style = (Style)FindResource(request.Danger ? "Btn.Danger" : "Btn.Primary");
            OverlayCancel.Visibility = Visible(request.ConfirmText != "OK");
        }

        public void ShowOverlayForScreenshot(ConfirmRequest request)
        {
            FillOverlay(request);
            Overlay.Visibility = Visibility.Visible;
        }

        public void HideOverlay()
        {
            CloseOverlay(false);
        }

        private static Visibility Visible(bool on)
        {
            return on ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Keeps a long device list from pushing the buttons off the window.</summary>
        private static List<string> Shorten(List<string> names)
        {
            const int max = 6;
            if (names.Count <= max) return names;
            List<string> shown = names.Take(max).ToList();
            shown.Add("and " + (names.Count - max) + " more");
            return shown;
        }

        private void ShowMessage(string title, string message)
        {
            FillOverlay(new ConfirmRequest { Title = title, Intro = message, ConfirmText = "OK" });
            OpenOverlay();
        }

        private void OnOverlayConfirm(object sender, RoutedEventArgs e)
        {
            CloseOverlay(true);
        }

        private void OnOverlayCancel(object sender, RoutedEventArgs e)
        {
            CloseOverlay(false);
        }

        private void CloseOverlay(bool result)
        {
            Overlay.Visibility = Visibility.Collapsed;
            Body.IsEnabled = true;
            TaskCompletionSource<bool> pending = overlayResult;
            overlayResult = null;
            pending?.TrySetResult(result);
        }
    }
}
