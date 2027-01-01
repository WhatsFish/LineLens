using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;

namespace LineLens;

public partial class SettingsPage
{
    private readonly Connections connections;
    private readonly ModelSettings? temporary;
    private readonly bool unreadable;
    private ModelSettings? editing;
    private bool loading;
    private CancellationTokenSource? detection;
    private LocalModels[] local;
    internal event Action<LocalModels[]>? Discovered;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    private sealed record ConnectionRow(ModelSettings Profile, bool Active, bool Automatic, bool First)
    {
        public string Title => ModelPreset.Resolve(Profile.Provider, Profile.PresetId)?.Name ??
            (Profile.Provider == Provider.Magpie ? "Magpie" : Profile.Address);
        public string Status => Automatic ? "本机" : Profile.AllowText || Active ? "" : "未授权";
        public string Label => $"{(Active ? "已选择 " : "")}{Title} · {Profile.Model} {Status}";
        public string EditLabel => $"编辑 {Title}";
        public Visibility Selected => Active ? Visibility.Visible : Visibility.Collapsed;
        public Visibility Explain => Active && !Profile.AllowText ? Visibility.Visible : Visibility.Collapsed;
        public string Action => Profile.AllowText ? "撤回授权" : "允许发送文字";
        public string Disclosure => $"{Profile.Address}\n{ModelSettings.Disclosure}";
        public string PermissionHint => Profile.AllowText ? "停止待发请求，已发送的文字无法收回。" : Profile.Recipient;
        public Visibility Divider => First ? Visibility.Collapsed : Visibility.Visible;
        public ImageSource Icon => ProviderIcon(Profile.ServiceId);
    }

    internal static ImageSource ProviderIcon(string id)
    {
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 24, 24));
            if (id is "magpie" or "custom")
            {
                var pen = new Pen(Brushes.Teal, 2);
                dc.DrawEllipse(null, pen, new Point(12, 12), 10, 10);
                dc.DrawGeometry(null, pen, Geometry.Parse(id == "magpie" ? "M6,17 V7 L12,14 L18,7 V17" :
                    "M2,12 H22 M12,2 C5,8 5,16 12,22 C19,16 19,8 12,2"));
            }
            else
            {
                // The bundled 24×24 provider marks contain only filled paths.
                using var stream = typeof(SettingsPage).Assembly.GetManifestResourceStream($"LineLens.{id}.svg")!;
                var svg = XElement.Load(stream);
                foreach (var path in svg.Elements(svg.Name.Namespace + "path"))
                {
                    var color = (string?)path.Attribute("fill") ?? (string?)svg.Attribute("fill") ?? "Black";
                    var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color))
                        { Opacity = (double?)path.Attribute("fill-opacity") ?? 1 };
                    dc.DrawGeometry(brush, null, Geometry.Parse((string)path.Attribute("d")!));
                }
            }
        }
        group.Freeze();
        return new DrawingImage(group);
    }

    private void ShowConnections()
    {
        Editor.Visibility = Visibility.Collapsed;
        Detect.Visibility = Visibility.Visible;
        BackToList.Visibility = Visibility.Collapsed;
        ConnectionList.Visibility = AddService.Visibility = Visibility.Visible;
        SectionTitle.Text = "学习方式";
        bool localMode = connections.Active == null && temporary == null;
        LocalMark.Visibility = localMode ? Visibility.Visible : Visibility.Collapsed;
        LocalChoice.SetResourceReference(BackgroundProperty, localMode ? "ConnectionSelected" : "ConnectionSurface");
        Enable.IsDefault = false;
        RenderRows();
        if (IsLoaded) RefreshConnections(this, new());
    }

    private void ChooseLocal(object sender, RoutedEventArgs e)
    {
        try { Commit(connections with { LocalOnly = true }); }
        catch (StudyException ex) { ListError.Text = ex.Message; }
    }

    private void ChangeTextAccess(object sender, RoutedEventArgs e)
    {
        if (disposed || sender is not Button { DataContext: ConnectionRow { Active: true } row } ||
            row.Profile != (connections.Active ?? temporary) || !ConnectionList.IsVisible) return;
        var active = row.Profile;
        try
        {
            Value = store.SetPermission(active, !active.AllowText, unsaved: active == temporary);
            Models = DirectoryFor(active) ?? [];
            Saved?.Invoke();
        }
        catch (StudyException ex) { ListError.Text = ex.Message; }
    }

    private void RenderRows()
    {
        var rows = new List<ConnectionRow>();
        if (temporary != null) rows.Add(new(temporary, true, false, true));
        foreach (var profile in connections.Profiles.OrderByDescending(p => p == connections.Active))
            rows.Add(new(profile, profile == connections.Active, false, rows.Count == 0));
        foreach (var service in local)
        {
            if (rows.Any(row => row.Profile.ModelsEndpoint() == service.Profile.ModelsEndpoint())) continue;
            rows.Add(new(service.Profile, false, true, rows.Count == 0));
        }
        Rows.ItemsSource = rows;
        EmptyList.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectConnection(object sender, RoutedEventArgs e)
    {
        if (disposed || sender is not Button { DataContext: ConnectionRow row }) return;
        if (row.Automatic)
        {
            BeginEdit(row.Profile, DirectoryFor(row.Profile));
            return;
        }
        if (row.Active)
        {
            Discarded?.Invoke();
            return;
        }
        try
        {
            Models = DirectoryFor(row.Profile) ?? [];
            Commit(connections with { Selected = row.Profile.ConnectionId, LocalOnly = false });
        }
        catch (StudyException ex) { ListError.Text = ex.Message; }
    }

    private void Commit(Connections updated)
    {
        store.Write(updated);
        Value = updated.Active;
        if (!guided && updated.Active != null && updated.Active == connections.Active) Discarded?.Invoke();
        else Saved?.Invoke();
    }

    private void EditConnection(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ConnectionRow row })
            BeginEdit(row.Profile, DirectoryFor(row.Profile));
    }

    private void AddConnection(object sender, RoutedEventArgs e) => BeginEdit(null);

    private void ReturnToConnections(object sender, RoutedEventArgs e)
    {
        if (edited && MessageBox.Show(Window.GetWindow(this), "放弃尚未保存的模型更改？", "返回连接列表",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        pending?.Cancel();
        pending = null;
        SampleCard = null;
        edited = false;
        Error.Text = "";
        DiscardPrompt.Visibility = Visibility.Collapsed;
        ShowConnections();
        UpdateActivity();
        AddService.Focus();
    }

    private void BeginEdit(ModelSettings? current, string[]? models = null)
    {
        refreshTimer.Stop();
        detection?.Cancel();
        loading = true;
        editing = current == null ? null : connections.Profiles.FirstOrDefault(p =>
            p.Provider == current.Provider && p.Address == current.Address);
        ConnectionList.Visibility = AddService.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        BackToList.Visibility = unreadable ? Visibility.Collapsed : Visibility.Visible;
        Remove.Visibility = editing == null ? Visibility.Collapsed : Visibility.Visible;
        SectionTitle.Text = editing != null ? "编辑连接" : connections.Profiles.Length == 0 ? "连接你的第一个模型" : "添加服务";
        if (current?.Provider == Provider.Catalog)
            Service.SelectedItem = Service.Items.OfType<ComboBoxItem>().Single(i => i.Tag as string == current.PresetId);
        else
            Service.SelectedIndex = (int)(current?.Provider ?? Provider.Magpie);
        Address.Text = current?.Address ?? ModelSettings.MagpieAddress;
        Protocol.SelectedIndex = current?.Chat == true ? 0 : 1;
        Secret.Password = current?.Key ?? "";
        Model.ItemsSource = Models = models is { Length: > 0 } ? models :
            ModelPreset.Resolve(SelectedProvider, SelectedId)?.Models ?? [];
        Model.Text = current?.Model ?? "";
        Streaming.IsChecked = current?.Streaming ?? true;
        FastStudy.IsChecked = current?.FastStudy ?? true;
        ShareText.IsChecked = current?.AllowText == true;
        if (current == null && DirectoryFor(ModelSettings.Magpie()) is { } magpie)
        {
            Model.ItemsSource = Models = magpie;
            Model.Text = Tutor.PreferredModel(magpie);
        }
        ShowProvider();
        loading = false;
        Enable.IsDefault = true;
        UpdateOptions();
        if (IsLoaded) Service.Focus();
    }

    private void ShowProvider()
    {
        var preset = ModelPreset.Resolve(SelectedProvider, SelectedId);
        string id = preset?.Id ?? (SelectedProvider == Provider.Magpie ? "magpie" : "custom");
        Detect.Visibility = Visibility.Collapsed;
        ServiceIcon.Source = ProviderIcon(id);
        Dashboard.NavigateUri = preset?.Dashboard;
        KeyLink.Text = preset?.Dashboard == null ? "" : "创建密钥 ↗";
        ProviderHint.Text = preset?.Hint ?? preset?.Address ?? "";
        Advanced.IsExpanded = SelectedProvider == Provider.Custom ||
            SelectedProvider == Provider.Magpie && Address.Text != ModelSettings.MagpieAddress;
        UpdateKeyPanel();
        if (!loading)
        {
            Remove.Visibility = editing?.ServiceId == id ? Visibility.Visible : Visibility.Collapsed;
            if (editing != null) SectionTitle.Text = editing.ServiceId == id ? "编辑连接" : "添加服务";
        }
        if (!loading && local.FirstOrDefault(p => p.Profile.ServiceId == id) is { Ids: var ids })
        {
            Model.ItemsSource = Models = ids;
            Model.Text = id == "magpie" ? Tutor.PreferredModel(ids) : preset?.Models.FirstOrDefault(ids.Contains) ?? ids[0];
        }
    }

    private void UpdateKeyPanel()
    {
        bool anonymous = !Advanced.IsExpanded && Secret.Password.Length == 0 &&
            local.Any(p => p.Profile.Provider == SelectedProvider && p.Profile.PresetId == SelectedId && p.Profile.Address == Address.Text);
        KeyPanel.Visibility = anonymous && !guided ? Visibility.Collapsed : Visibility.Visible;
    }

    private string[]? DirectoryFor(ModelSettings profile) => local.FirstOrDefault(p =>
        p.Profile.ServiceId == profile.ServiceId && p.Profile.Address == profile.Address)?.Ids;

    private void Recheck(object? sender, EventArgs e) => RefreshConnections(this, new());

    private async void RefreshConnections(object sender, RoutedEventArgs e)
    {
        if (disposed || !ConnectionList.IsVisible) return;
        refreshTimer.Stop();
        detection?.Cancel();
        using var current = new CancellationTokenSource();
        detection = current;
        if (Rows.Items.Count == 0) EmptyList.Text = "正在检测本机服务…";
        try
        {
            var found = await LocalModels.DiscoverAsync(transport, current.Token);
            bool changed = !found.Select(p => (p.Profile.ServiceId, p.Profile.Model))
                .SequenceEqual(local.Select(p => (p.Profile.ServiceId, p.Profile.Model)));
            local = found;
            if (changed) RenderRows();
            EmptyList.Text = "未检测到本机模型，可启动服务或添加连接。";
            Discovered?.Invoke(found);
            refreshTimer.Start();
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        finally { if (detection == current) detection = null; }
    }
}
