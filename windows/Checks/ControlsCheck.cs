using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LineLens;
using static StudyCheck;

internal static class ControlsCheck
{
    private sealed class Registration(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    public static async Task RunAsync(string? directory)
    {
        var folder = Directory.CreateTempSubdirectory("LineLens-controls-");
        var video = new SampleWindow { ShowActivated = false, ShowInTaskbar = false };
        await using var mock = new MockTutor();
        await mock.StartAsync();
        video.Show();
        var target = Program.Target(video);
        var registered = new Dictionary<VideoChord, Action>();
        var blocked = new HashSet<VideoChord>();
        IDisposable Register(VideoChord chord, Action action)
        {
            if (blocked.Contains(chord) || !registered.TryAdd(chord, action)) throw new Win32Exception(1409);
            return new Registration(() => registered.Remove(chord));
        }
        string copied = "";
        var store = new SettingsStore(Path.Combine(folder.FullName, "test.dat"));
        var model = ModelSettings.Magpie(ModelSettings.DefaultModel, mock.Address, allowText: true);
        var settingsFile = Path.Combine(folder.FullName, "extraction.json");
        MainWindow Create(string? discovery = null)
        {
            var session = new FollowSession(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ""; }, folder.FullName);
            var window = new MainWindow(store, () => target, discovery, text => copied = text, () => [target],
                folder.FullName, Register, session) { ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            return window;
        }
        var main = Create();
        async Task CloseMain()
        {
            await main.Book.InitializeAsync();
            main.Close();
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(registered.Count == 0, "Shortcut registration survived close");
        }
        MenuItem OpenPicker()
        {
            main.WindowState = WindowState.Normal;
            Click(main.FollowToggle);
            return main.FollowToggle.ContextMenu.Items.OfType<MenuItem>().Single(item => item.IsCheckable);
        }
        void Pick()
        {
            var menu = main.FollowToggle.ContextMenu;
            Click(menu.Items.OfType<MenuItem>().Single(item => !item.IsCheckable));
            menu.IsOpen = false;
        }
        async Task Stop()
        {
            main.OnFollowShortcut(null);
            await main.Follow.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            main.FollowPanel!.Close();
        }
        async Task Caption(string text)
        {
            Require(main.Follow.Live, "Missing live session");
            main.Follow.RecordStudy(target, text);
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
        }
        try
        {
            await UpdateCheck.UiAsync(folder.FullName, directory);
            Require(main.ShortcutLabel.Text == "Alt+1" && main.FollowHint.Text == "Alt+2" &&
                main.Follow.Extraction.Enabled && !File.Exists(settingsFile), "Unexpected initial defaults");
            registered[VideoChord.Mask]();
            Require(main.Follow.IndependentMask && main.Follow.MaskTarget == target && !main.Follow.Live,
                "Mask shortcut started follow or missed foreground");
            registered[VideoChord.Follow]();
            try { main.EnsureIdleForUpdate(); throw new InvalidOperationException("Update interrupted follow"); }
            catch (InvalidDataException) { Require(main.Follow.Live, "Follow stopped on upgrade"); }
            var panel = main.FollowPanel!;
            await Caption("This caption must stay local.");
            Require(!main.Follow.Learning.Enabled && panel.OptIn.IsChecked == false &&
                panel.LearningHint.Text.Contains("未连接") && mock.Batches.IsEmpty, "No model advertised extraction");
            await Configure(main, mock);
            await Caption("Not even after saving.");
            Require(!main.Follow.Learning.Enabled && mock.Batches.IsEmpty, "Settings silently enabled extraction");
            main.OnFollowShortcut(null);
            Require(main.Follow.MaskTarget == target, "Stopped independent mask with follow");
            registered[VideoChord.Mask]();
            Require(main.Follow.MaskTarget == null, "Repeated shortcut did not stop mask");
            panel.Close();
            await CloseMain();
            store.Save(null);
            main = Create(mock.Address);
            registered[VideoChord.Follow]();
            Click(main.FollowPanel!.MaskToggle);
            Require(main.Follow.MaskTarget == target && !main.Follow.IndependentMask, "Temporary mask not scoped to follow");
            await Until(() => main.ModelName.Text.Contains(model.Model), "discovery");
            await Caption("Not after discovery either.");
            Require(!main.Follow.Learning.Enabled && !main.Follow.Learning.Used && mock.Batches.IsEmpty,
                "Discovery activated a session started offline");
            await Stop();
            Require(main.Follow.MaskTarget == null, "Temporary mask survived follow");
            registered[VideoChord.Follow]();
            await Caption("The discovered service has no permission.");
            Require(!main.Follow.Learning.Used && mock.Batches.IsEmpty, "Hotkey treated discovery as authorization");
            LearningUiCheck.Toggle(main.FollowPanel!.OptIn);
            Require(main.FollowPanel.ExtractionPermission.IsVisible, "Missing inline permission for detected service");
            Click(main.FollowPanel.ExtractionPermission.Decline);
            Require(!main.Follow.Learning.Enabled && main.FollowPanel.OptIn.IsChecked == false &&
                main.Follow.Extraction.Enabled && mock.Batches.IsEmpty, "Header bypassed permission");
            await Stop();
            var local = OpenPicker();
            Require(!local.IsEnabled && !local.IsChecked && local.Header.ToString()!.Contains("未授权"), "Picker misrepresented permission");
            Pick();
            await Caption("Keep this one on the device.");
            await Stop();
            await Until(() => main.Standby is { IsVisible: true }, "unapproved standby");
            Click(main.Standby!.Follow);
            await Caption("Still local through the standby bar.");
            Require(!main.Follow.Learning.Used && mock.Batches.IsEmpty, "Standby or picker bypassed permission");
            await Stop();
            main.WindowState = WindowState.Normal;
            main.Result.Text = "Please bring the umbrella.";
            Click(main.Study);
            await WordCheck.ChooseAsync(main, "umbrella");
            Require(mock.Requests.IsEmpty && main.Status.Text.Contains("允许"), "Unapproved study or lookup sent text");
            await CloseMain();
            WriteLegacyProfile(Path.Combine(folder.FullName, "test.dat"), new
            {
                model.Provider, model.Address, model.Model, model.Key, model.Chat
            });
            main = Create();
            registered[VideoChord.Follow]();
            await Caption("A saved connection is not consent.");
            await Stop();
            main.WindowState = WindowState.Normal;
            Require(mock.CatalogRequests == 1 && mock.Batches.IsEmpty, "A saved profile bypassed consent");
            await SetPermission(main, true);
            Require(store.Load()?.AllowText == true && mock.Batches.IsEmpty && mock.Requests.IsEmpty,
                "Permission was not saved or saving sent text");
            var root = (FrameworkElement)main.Content;
            main.Width = main.MinWidth;
            main.Height = main.MinHeight;
            main.ApplyTheme(false);
            await Shot(root, directory, "Home-light");
            Click(main.ModelButton);
            var privacy = main.Preferences!;
            await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Require(Window.GetWindow(privacy) == main && !main.Page.IsVisible && main.ReturnToStudy.IsVisible,
                "Settings not in main window");
            await Shot(root, directory, "Settings-light");
            main.ApplyTheme(true);
            await Shot(root, directory, "Settings-dark");
            Click(ConnectionButton(privacy, 0, true));
            await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
            privacy.Service.IsDropDownOpen = true;
            await Until(() => privacy.Service.ItemContainerGenerator.ContainerFromIndex(0) is ComboBoxItem { IsVisible: true },
                "dark service menu");
            var popup = (System.Windows.Controls.Primitives.Popup)privacy.Service.Template.FindName("PART_Popup", privacy.Service);
            await Shot((FrameworkElement)popup.Child, directory, "Service-dark");
            privacy.Service.IsDropDownOpen = false;
            Require(privacy.ShareText.IsChecked == true &&
                privacy.Privacy.NavigateUri.AbsoluteUri == "https://whatsfish.github.io/LineLens/privacy/" &&
                privacy.ReportContent.NavigateUri.AbsoluteUri == "https://github.com/WhatsFish/LineLens/issues",
                "Saved choice or policy unavailable");
            Require(!privacy.Details.IsVisible && !privacy.Diagnostics.IsExpanded, "Secondary details open by default");
            privacy.Disclosure.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
            Require(privacy.Details.IsVisible && privacy.ShareText.IsChecked == true, "Details changed permission");
            await Shot(root, directory, "Settings-details");
            privacy.Disclosure.RaiseEvent(new RoutedEventArgs(System.Windows.Documents.Hyperlink.ClickEvent));
            Require(!privacy.Details.IsVisible && privacy.Service.Focus(), "Cannot return to service");
            Require(privacy.Service.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                privacy.Secret.IsKeyboardFocusWithin, "Tab skipped service key");
            Require(privacy.Test.Focus() && privacy.Test.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                privacy.Enable.IsKeyboardFocused && privacy.Enable.IsDefault, "Model keyboard actions");
            await Until(() => privacy.RecheckVideo.IsEnabled, "video component check");
            if (privacy.VideoWarning.IsVisible)
                Require(privacy.Enable.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                    privacy.RecheckVideo.IsKeyboardFocused, "Tab skipped video recovery");
            Require(Keyboard.FocusedElement is UIElement current && current.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                privacy.Shortcuts.IsKeyboardFocusWithin, "Tab did not reach video shortcuts");
            var lastRow = (StackPanel)privacy.ShortcutRows.Children[^1];
            Require(lastRow.Children[^1].Focus() && lastRow.Children[^1].MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                privacy.SaveStills.IsKeyboardFocused, "Tab skipped still capture preference");
            Require(privacy.SaveStills.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)) &&
                privacy.Memo.IsKeyboardFocusWithin, "Tab skipped sync settings");
            privacy.Diagnostics.IsExpanded = true;
            await Until(() => privacy.SettingsScroll.VerticalOffset > 0 && privacy.Entries.IsVisible, "short settings scroll");
            Require(main.ReturnToStudy.Focus() && main.ReturnToStudy.TranslatePoint(new Point(), main).Y <
                privacy.TranslatePoint(new Point(), main).Y, "Back scrolled out of view");
            privacy.Model.Text = "another";
            Require(privacy.ShareText.IsChecked == false, "Changing the model retained permission");
            privacy.ShareText.IsChecked = true;
            privacy.Address.Text = mock.Address + "/new";
            Require(privacy.ShareText.IsChecked == false, "Changing the recipient retained permission");
            privacy.ShareText.IsChecked = true;
            privacy.Protocol.SelectedIndex = 0;
            Require(privacy.ShareText.IsChecked == false, "Changing the protocol retained permission");
            privacy.ShareText.IsChecked = true;
            privacy.Secret.Password = mock.Key;
            Require(privacy.ShareText.IsChecked == false, "Changing the key retained permission");
            Click(main.ReturnToStudy);
            Require(privacy.DiscardPrompt.IsVisible && !privacy.Enable.IsDefault, "Back silently discarded changes");
            Click(privacy.KeepEditing);
            Require(privacy.Secret.Password == mock.Key && privacy.Enable.IsDefault, "Lost draft");
            privacy.Service.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0,
                Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
            Require(privacy.DiscardPrompt.IsVisible, "Escape bypassed unsaved changes");
            Click(privacy.Discard);
            await main.Dispatcher.InvokeAsync(main.UpdateLayout, DispatcherPriority.ApplicationIdle);
            Require(main.Preferences == null && main.ModelButton.IsKeyboardFocused && store.Load()?.AllowText == true &&
                main.ModelName.Text == model.Model && main.WindowState == WindowState.Normal, "Discard changed saved model");
            await Shot(root, directory, "Home-dark");
            Click(main.Settings);
            var testing = main.Preferences!;
            Click(ConnectionButton(testing, 0, true));
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.Respond = async (context, _) =>
            {
                started.TrySetResult();
                using var registration = context.RequestAborted.Register(() => cancelled.TrySetResult());
                await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            };
            Click(testing.Test);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Require(main.SettingsActivity.Text.Contains("验证"), "Missing activity");
            await Shot(root, directory, "Testing");
            testing.Service.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(main), 0,
                Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
            await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(3));
            mock.Respond = null;
            Require(main.Preferences == null && main.SettingsActivity.Text == "" && main.Page.IsVisible,
                "Escape left model test running");
            await CheckCatalogConsent(Path.Combine(folder.FullName, "catalog.dat"), mock.Key);
            Require(OpenPicker().IsChecked && !main.Follow.Live && mock.Batches.IsEmpty, "Picker did not reflect default");
            await Shot(main.FollowToggle.ContextMenu, directory, "Picker");
            Pick();
            panel = main.FollowPanel!;
            Require(panel.OptIn.IsChecked == true && main.Follow.Learning.Enabled && mock.Batches.IsEmpty,
                "Picker default failed or submitted the previous session");
            await Caption("The first new caption.");
            Require(mock.Batches.Single().SequenceEqual(["The first new caption."]), "Default did not send just the new caption");
            await Shot((FrameworkElement)panel.Content, directory, "Follow");
            LearningUiCheck.Toggle(panel.OptIn);
            await Caption("Nothing to extract now.");
            Require(!new ExtractionPreference(folder.FullName).Enabled && mock.Batches.Count == 1, "Header off not saved");
            await Stop();
            var preference = OpenPicker();
            Require(!preference.IsChecked, "Picker ignored header");
            Pick();
            await Caption("Another local session.");
            Require(!main.Follow.Learning.Used && mock.Batches.Count == 1, "Disabled picker sent text");
            await Stop();
            await CloseMain();
            store.Save(model);
            main = Create();
            await Shot((FrameworkElement)main.Content, directory, "Home");
            registered[VideoChord.Follow]();
            await Caption("After restarting, still local.");
            Require(!main.Follow.Learning.Enabled && mock.Batches.Count == 1, "Restart or hotkey ignored off");
            await Stop();
            await Until(() => main.Standby is { IsVisible: true }, "standby");
            Require(Equals(main.Standby!.Study.Content, "精读  Alt+1") && Equals(main.Standby.Follow.Content, "跟看  Alt+2"),
                "Incorrect standby shortcuts");
            Click(main.Standby!.Follow);
            await Caption("Not this old line.");
            await Caption("Only the current line.");
            Require(mock.Batches.Count == 1, "Standby ignored off");
            LearningUiCheck.Toggle(main.FollowPanel!.OptIn);
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(mock.Batches.Count == 2 && mock.Batches.Last().SequenceEqual(["Only the current line."]) &&
                new ExtractionPreference(folder.FullName).Enabled, "Manual re-enable replayed private history");
            await Configure(main, mock);
            await Caption("Keep this out of the replacement service.");
            Require(mock.Batches.Count == 2 && !main.Follow.Learning.Enabled && main.Follow.Extraction.Enabled,
                "Service change resumed extraction or changed preference");
            await Stop();
            await CloseMain();
            store.Save(model);
            main = Create();
            registered[VideoChord.Follow]();
            await Caption("Fresh after switching on.");
            Require(mock.Batches.Count == 3 && mock.Batches.Last().Single() == "Fresh after switching on.",
                "Re-enable did not persist across restart");
            await Stop();
            await CheckWithdrawal();
            await SetPermission(main, true);
            preference = OpenPicker();
            preference.IsChecked = false;
            Click(preference);
            main.FollowToggle.ContextMenu.IsOpen = false;
            Require(!main.Follow.Live && !new ExtractionPreference(folder.FullName).Enabled, "Picker choice not saved");
            main.WindowState = WindowState.Minimized;
            await Until(() => main.Standby is { IsVisible: true }, "standby after preference");
            Click(main.Standby!.Follow);
            await Caption("Off via picker.");
            Require(!main.Follow.Learning.Enabled && mock.Batches.Count == 4, "Picker off did not affect standby");
            await Stop();
            preference = OpenPicker();
            preference.IsChecked = true;
            Click(preference);
            Pick();
            mock.Extract = (_, _) => Task.FromResult("invalid");
            await Caption("Recoverable error.");
            Require(main.Follow.Learning.Error != null && main.FollowPanel!.Retry.IsVisible, "Missing extraction error");
            mock.Extract = (_, _) => Task.FromResult("""[{"quote":"not in the source","index":0,"kind":"短语","meaning":"无关"}]""");
            Click(main.FollowPanel!.Retry);
            await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
            Require(main.Follow.Learning is { Error: null, PendingCount: 0, SkippedCount: 1 } &&
                main.FollowPanel.LearningHint.Text.Contains("已跳过") && !main.FollowPanel.Retry.IsVisible &&
                !main.FollowPanel.ExtractionNotice.IsVisible, "Skipped quote left an error or retry visible");
            await Shot((FrameworkElement)main.FollowPanel.Content, directory, "Skipped");
            mock.Extract = (_, _) => Task.FromResult("""[{"quote":"take turns","index":0,"kind":"短语","meaning":"轮流"}]""");
            await Caption("We can take turns.");
            Require(main.Follow.Learning.Review.Single().Point.Quote == "take turns" &&
                !main.FollowPanel.LearningHint.Text.Contains("跳过") && main.Follow.History.Lines.Count == 2,
                "A miss poisoned a newer valid highlight or discarded history");
            await Shot((FrameworkElement)main.FollowPanel.Content, directory, "Recovered");
            main.FollowPanel!.Close();
            Require(new ExtractionPreference(folder.FullName).Enabled, "Error or close rewrote the preference");
            Console.WriteLine("PASS picker, header, hotkey, standby, restart, no model, discovery, service change, no history replay, error and close");

            main.WindowState = WindowState.Normal;
            main.Result.Text = "We chose another word.";
            Require(!main.HandleShortcut(Key.D, ModifierKeys.Control) && !main.HandleShortcut(Key.Enter, ModifierKeys.Control)
                && main.Lookup.ContextMenu == null && mock.Requests.IsEmpty, "Removed study or word key acted");
            Click(main.Study);
            await Until(() => main.CopyNotes.IsEnabled, "study button");
            main.SourceLine.SelectAll();
            Require(main.SourceLine.IsVisible && ApplicationCommands.Copy.CanExecute(null, main.SourceLine), "Standard copy unavailable");
            Require(!main.HandleShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift) && copied == "" &&
                !main.HandleShortcut(Key.C, ModifierKeys.Control), "Removed copy key or intercepted standard Ctrl+C");
            Click(main.CopyNotes);
            Require(copied.StartsWith(main.Result.Text) && mock.Requests.Count == 1, "Copy button");
            await WordCheck.ChooseAsync(main, "word");
            await Until(() => main.CopyNotes.IsEnabled, "word button");
            Require(mock.Lookups.Single().Focus == "word", "Word button submitted wrong term");
            Click(main.Lookup);
            Require(main.HandleShortcut(Key.Escape, ModifierKeys.None) && main.Lookup.ContextMenu is not { IsOpen: true } &&
                main.WindowState == WindowState.Normal, "Esc closed the app before the lookup menu");
            await CloseMain();
            blocked.Add(VideoChord.Follow);
            main = Create();
            Require(main.ShortcutLabel.Text == "Ctrl+1" && main.FollowHint.Text == "Ctrl+2" &&
                registered.Keys.ToHashSet().SetEquals([VideoChord.AlternateStudy, VideoChord.AlternateFollow, VideoChord.Mask]), "Mixed fallback labels");
            Click(main.Settings);
            var settings = main.Preferences!;
            settings.Shortcuts.IsExpanded = true;
            await Until(() => settings.ShortcutRows.Children.Count == 3, "three video actions");
            var firstRow = (StackPanel)settings.ShortcutRows.Children[0];
            var modifiers = (ComboBox)firstRow.Children[1];
            var key = (ComboBox)firstRow.Children[2];
            Require(modifiers.Items.Count == 2 && Equals(modifiers.SelectedItem, "Ctrl"), "Unexpected default picker choices");
            modifiers.SelectedItem = "Alt";
            key.SelectedItem = '2';
            Click((Button)firstRow.Children[3]);
            Require(main.ShortcutLabel.Text == "Ctrl+1" && Equals(modifiers.SelectedItem, "Ctrl") && Equals(key.SelectedItem, '1'),
                "Rejected pair leaked into the picker");
            key.SelectedItem = '5';
            Click((Button)firstRow.Children[3]);
            Require(main.ShortcutLabel.Text == "Ctrl+5" && main.FollowHint.Text == "Ctrl+2", "Picker failed to apply");
            Click(main.ReturnToStudy);
            await CloseMain();
            blocked.Clear();
            main = Create();
            Require(main.ShortcutLabel.Text == "Ctrl+5" && main.FollowHint.Text == "Ctrl+2", "Fallback partner lost on restart");
            await CloseMain();
            File.Delete(Path.Combine(folder.FullName, "shortcuts.json"));
            blocked.UnionWith([VideoChord.Follow, VideoChord.AlternateStudy, VideoChord.Mask, VideoChord.AlternateMask]);
            main = Create();
            Require(registered.Count == 0 && main.ShortcutError.IsVisible && main.FollowError.IsVisible &&
                main.ShortcutLabel.Text == "" && main.FollowHint.Text == "" && main.FollowToggle.IsEnabled, "Conflict labels");
            Require(main.MaskError.IsVisible && main.MaskToggle.IsEnabled, "Manual mask unavailable after conflicts");
            Click(main.MaskToggle);
            var maskMenu = main.MaskToggle.ContextMenu;
            Click(maskMenu.Items.OfType<MenuItem>().Single());
            maskMenu.IsOpen = false;
            Require(main.Follow.MaskTarget == target && !main.Follow.Live, "Conflicts blocked mask picker");
            Click(main.MaskToggle);
            foreach (var entry in new[] { main.ShortcutError, main.FollowError, main.MaskError })
            {
                Click(entry);
                await Until(() => main.Preferences is { Shortcuts.IsExpanded: true, ShortcutRows.Children.Count: 3 },
                    "Conflict action did not open shortcut settings");
                Click(main.ReturnToStudy);
            }
            await Shot((FrameworkElement)main.Content, directory, "Conflict");
            Console.WriteLine("PASS no extra application shortcuts, working study/lookup/copy buttons and conflict settings entry");

            async Task CheckWithdrawal()
            {
                var response = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                mock.Extract = (_, _) => response.Task;
                try
                {
                    registered[VideoChord.Follow]();
                    main.Follow.RecordStudy(target, "We can take turns.");
                    await Until(() => mock.Batches.Count == 4, "pending authorized request");
                    main.Follow.RecordStudy(target, "Keep the next caption here.");
                    Require(main.Follow.Learning.PendingCount == 2, "Expected queued text");
                    main.OnFollowShortcut(null);
                    Require(main.Follow.Learning.Busy, "The stop drain did not start");
                    main.WindowState = WindowState.Normal;
                    await SetPermission(main, false);
                    response.SetResult("""[{"index":0,"kind":"短语","quote":"take turns","meaning":"轮流"}]""");
                    await main.Follow.Learning.Completion.WaitAsync(TimeSpan.FromSeconds(3));
                    Require(mock.Batches.Count == 4 && !main.Follow.Learning.Enabled && main.Follow.Learning.PendingCount == 0 &&
                        main.Follow.Learning.Review.Count == 0 && store.Load()?.AllowText == false && main.Follow.Extraction.Enabled,
                        "Withdrawal leaked a queued caption or accepted a late result");
                    await CloseMain();
                    main = Create();
                    registered[VideoChord.Follow]();
                    await Caption("No permission after restart.");
                    await Stop();
                    Require(mock.Batches.Count == 4 && !main.Follow.Learning.Used, "Restart ignored withdrawal");
                    main.WindowState = WindowState.Normal;
                    Console.WriteLine("PASS discovery, saved-profile permission, recipient change, stopped queue withdrawal and restart");
                }
                finally
                {
                    response.TrySetResult("[]");
                    mock.Extract = (_, _) => Task.FromResult("[]");
                }
            }
        }
        finally
        {
            if (main.IsLoaded) await CloseMain();
            video.Close();
            folder.Delete(true);
        }
    }

    private static void WriteLegacyProfile(string path, object profile)
    {
        var data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(profile);
        File.WriteAllBytes(path, System.Security.Cryptography.ProtectedData.Protect(data, null,
            System.Security.Cryptography.DataProtectionScope.CurrentUser));
    }

    private static async Task CheckCatalogConsent(string path, string key)
    {
        var store = new SettingsStore(path);
        WriteLegacyProfile(path, new
        {
            Provider = 1, Address = "https://api.deepseek.com", Model = "legacy", Key = key, Chat = true
        });
        var old = store.Load();
        Require(old is { Provider: Provider.DeepSeek, AllowText: false, Model: "legacy" } && old.Key == key,
            "A legacy numeric provider changed or received implicit permission");
        using var client = new System.Net.Http.HttpClient(new ModelSettingsCheck.SampleApi(
            "https://api.moonshot.cn/v1", "kimi-k3.2-flash", key, true, true));
        using var dialog = new SettingsPage(store, old, transport: client);
        dialog.ShareText.IsChecked = true;
        dialog.Service.SelectedItem = dialog.Service.Items.OfType<ComboBoxItem>()
            .Single(i => i.Tag as string == "moonshotai-cn");
        Require(dialog.ShareText.IsChecked == false && dialog.Secret.Password.Length == 0,
            "Switching to a catalog preset retained permission or credentials");
        dialog.Secret.Password = key;
        dialog.ShareText.IsChecked = true;
        Click(dialog.Enable);
        await Until(() => dialog.Enable.IsEnabled, "Kimi validation");
        var saved = store.Load() ?? throw new InvalidOperationException("Missing catalog profile");
        Require(saved is { Provider: Provider.Catalog, PresetId: "moonshotai-cn", AllowText: true } &&
            saved.Endpoint().AbsoluteUri == "https://api.moonshot.cn/v1/chat/completions", "Catalog choice did not survive restart");
        var restored = new SettingsPage(store, saved);
        Require(restored.ShareText.IsChecked == true && restored.Model.Text == saved.Model,
            "Opening settings discarded consent or the saved model");
        restored.Service.SelectedIndex = (int)Provider.OpenAI;
        Require(restored.ShareText.IsChecked == false && restored.Secret.Password.Length == 0 &&
            restored.Protocol.SelectedIndex == 1, "Changing back to a legacy provider reused permission or the old protocol");
        restored.Dispose();
    }

    private static async Task Shot(FrameworkElement root, string? directory, string name)
    {
        if (directory == null) return;
        await Task.Delay(350);
        await root.Dispatcher.InvokeAsync(root.UpdateLayout, DispatcherPriority.ApplicationIdle);
        UiCapture.Save(UiCapture.Render(root, Window.GetWindow(root)?.Background), Path.Combine(directory, name + ".png"));
    }
}
