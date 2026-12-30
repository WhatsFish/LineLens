using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;

namespace LineLens;

public partial class SettingsPage
{
    private readonly Connections connections;
    private readonly bool unreadable;
    private ModelSettings? editing;
    private bool loading;
    private CancellationTokenSource? detection;
    private readonly Dictionary<string, string[]> catalogs = [];

    private sealed record ConnectionRow(ModelSettings Profile, bool Active, string Status, bool Listed)
    {
        public string Title => ModelPreset.Resolve(Profile.Provider, Profile.PresetId)?.Name ??
            (Profile.Provider == Provider.Magpie ? "Magpie" : Profile.Address);
        public string Model => Profile.AllowText ? Profile.Model : $"仅本地 · {Profile.Model}";
        public string Label => $"{Check} {Title} · {Model} · {Status}";
        public string EditLabel => $"编辑 {Title}";
        public string Check => Active ? "✓" : "";
        public Visibility Hit => Listed ? Visibility.Visible : Visibility.Collapsed;
        public ImageSource Icon => ProviderIcon(Profile.ServiceId);
    }

    private static ImageSource ProviderIcon(string id)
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
        SectionTitle.Text = "模型与连接";
        Enable.IsDefault = false;
        RenderRows(false);
    }

    private void RenderRows(bool checking)
    {
        Rows.ItemsSource = connections.Profiles.Select(profile =>
        {
            var ids = Checkable(profile) ? catalogs.GetValueOrDefault(profile.ServiceId) : null;
            bool hit = ids?.Contains(profile.Model) == true;
            string status = !Checkable(profile) ? "手动测试" : hit ? "已连接" :
                ids != null ? "未列出" : checking ? "检测中" : "待验证";
            return new ConnectionRow(profile, profile == connections.Active, status, hit);
        }).ToArray();
    }

    private void SelectConnection(object sender, RoutedEventArgs e)
    {
        if (disposed || sender is not Button { DataContext: ConnectionRow row }) return;
        if (row.Active)
        {
            Discarded?.Invoke();
            return;
        }
        try
        {
            Models = Checkable(row.Profile) ? catalogs.GetValueOrDefault(row.Profile.ServiceId) ?? [] : [];
            Commit(connections with { Selected = row.Profile.ConnectionId, LocalOnly = false });
        }
        catch (StudyException ex) { ListError.Text = ex.Message; }
    }

    private void Commit(Connections updated)
    {
        store.Write(updated);
        Value = updated.Active;
        if (updated.Active != null && updated.Active == connections.Active) Discarded?.Invoke();
        else Saved?.Invoke();
    }

    private void EditConnection(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ConnectionRow row })
            BeginEdit(row.Profile, Checkable(row.Profile) ? catalogs.GetValueOrDefault(row.Profile.ServiceId) : null);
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
        loading = true;
        editing = current == null ? null : connections.Profiles.FirstOrDefault(p =>
            p.Provider == current.Provider && p.Address == current.Address);
        ConnectionList.Visibility = AddService.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Visible;
        BackToList.Visibility = connections.Profiles.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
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
        if (current == null && catalogs.TryGetValue("magpie", out var local))
        {
            Model.ItemsSource = Models = local;
            Model.Text = Tutor.PreferredModel(local);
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
        DiscoveryStatus.Visibility = Detect.Visibility = editing == null && (preset?.Local == true || id == "magpie")
            ? Visibility.Visible : Visibility.Collapsed;
        ServiceIcon.Source = ProviderIcon(id);
        Dashboard.NavigateUri = preset?.Dashboard;
        KeyLink.Text = preset?.Dashboard == null ? "" : "创建密钥 ↗";
        ProviderHint.Text = preset?.Hint ?? preset?.Address ?? "";
        Advanced.IsExpanded = SelectedProvider == Provider.Custom ||
            SelectedProvider == Provider.Magpie && Address.Text != ModelSettings.MagpieAddress;
        if (!loading)
        {
            Remove.Visibility = editing?.ServiceId == id ? Visibility.Visible : Visibility.Collapsed;
            if (editing != null) SectionTitle.Text = editing.ServiceId == id ? "编辑连接" : "添加服务";
        }
        if (catalogs.TryGetValue(id, out var ids) && !loading && (preset?.Local == true || id == "magpie"))
        {
            Model.ItemsSource = Models = ids;
            Model.Text = id == "magpie" ? Tutor.PreferredModel(ids) : preset?.Models.FirstOrDefault(ids.Contains) ?? ids[0];
        }
    }

    private static bool Checkable(ModelSettings profile) => profile.Provider != Provider.Custom &&
        profile.Address == ModelSettings.DefaultAddress(profile.Provider, profile.PresetId);

    private async void RefreshConnections(object sender, RoutedEventArgs e)
    {
        detection?.Cancel();
        using var current = new CancellationTokenSource();
        detection = current;
        catalogs.Clear();
        RenderRows(true);
        DiscoveryStatus.Text = "正在检测本机服务…";
        var probes = new List<ModelSettings> { ModelSettings.Magpie() };
        probes.AddRange(ModelPreset.All.Where(p => p.Local).Select(p => new ModelSettings
        {
            Provider = Provider.Catalog, PresetId = p.Id, Address = p.Address, Model = "", Key = "", Chat = p.Protocol == "chat"
        }));
        if (ConnectionList.IsVisible)
            probes.AddRange(connections.Profiles.Where(p => Checkable(p) && p.AllowText &&
                ModelPreset.Resolve(p.Provider, p.PresetId) is { Local: false }));
        async Task<(string Id, string[]? Models)> Probe(ModelSettings service)
        {
            var query = new ModelSettings { Provider = service.Provider, PresetId = service.PresetId, Address = service.Address,
                Model = "", Chat = service.Chat, Key = service.Key, Transport = transport };
            try
            {
                var ids = await Tutor.ModelsAsync(query, current.Token, service.Key.Length == 0 ? 2 : 5);
                return (service.ServiceId, ids);
            }
            catch (StudyException) { return (service.ServiceId, null); }
        }
        try
        {
            var cloud = probes.Where(p => p.Key.Length != 0).Select(Probe).ToArray();
            var localServices = probes.Where(p => p.Key.Length == 0).ToArray();
            var results = await Task.WhenAll(localServices.Select(Probe));
            if (current.IsCancellationRequested) return;
            foreach (var (serviceId, ids) in results)
                if (ids != null) catalogs[serviceId] = ids;
            var found = localServices.Where(p => catalogs.ContainsKey(p.ServiceId))
                .Select(p => $"{ModelPreset.Resolve(p.Provider, p.PresetId)?.Name ?? "Magpie"} · {catalogs[p.ServiceId].Length} 个模型");
            DiscoveryStatus.Text = found.Any() ? "检测到 " + string.Join("，", found) : "未检测到本机模型，可启动服务后重新检测或手填。";
            var id = SelectedProvider == Provider.Magpie ? "magpie" : SelectedId;
            if (Editor.IsVisible && editing == null && id != null && DiscoveryStatus.IsVisible &&
                Address.Text == ModelSettings.DefaultAddress(SelectedProvider, SelectedId) && Secret.Password.Length == 0 &&
                catalogs.TryGetValue(id, out var local) && pending == null && ShareText.IsChecked != true)
            {
                loading = true;
                string typed = Model.Text;
                Model.ItemsSource = Models = local;
                Model.Text = typed.Length > 0 && edited ? typed : id == "magpie" ? Tutor.PreferredModel(local) : local[0];
                loading = false;
                UpdateOptions();
            }
            var remote = await Task.WhenAll(cloud);
            if (current.IsCancellationRequested) return;
            foreach (var (serviceId, ids) in remote)
                if (ids != null) catalogs[serviceId] = ids;
            RenderRows(false);
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        finally { if (detection == current) detection = null; }
    }
}
