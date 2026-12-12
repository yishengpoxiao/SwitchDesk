using System.Windows;
using System.Windows.Controls;
using SwitchDesk.Core;

namespace SwitchDesk.App;

public partial class CheatReviewWindow : Window
{
    private readonly Row[] rows;
    public CheatImport[] SelectedFiles { get; private set; } = [];

    public CheatReviewWindow(CheatPlan plan, GameTitle[] games, string selectedTitle, DeviceInfo? device, string? source = null)
    {
        InitializeComponent();
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 48);
        MaxWidth = Math.Max(MinWidth, SystemParameters.WorkArea.Width - 48);
        var writable = device != null && !plan.PreviewOnly;
        Heading.Text = source switch { null => "本地金手指", CheatCatalog.Source => "社区金手指", _ => "下载的金手指" };
        Summary.Text = plan.Summary;
        Destination.Text = (source != null ? source + "  ·  " : "") +
            (device != null ? $"{device.Model} / {device.Environment}" : "仅预览 · 写入需连接完整应用模式的配套，并读取已安装的游戏本体");
        Hint.Text = source != null ? "仅导入勾选的文件，默认停用。下载内容未经游戏内验证。" :
            "仅导入勾选的文件，不覆盖已有构建。启用的文件可能在下次启动游戏时生效。";
        rows = plan.Files.Select(file =>
        {
            var game = games.FirstOrDefault(g => g.TitleId.Equals(file.TitleId, StringComparison.OrdinalIgnoreCase));
            return new Row(file, game?.Name ?? file.TitleId, writable)
            {
                Included = writable && plan.Files.Length == 1 && file.TitleId.Equals(selectedTitle, StringComparison.OrdinalIgnoreCase)
            };
        }).ToArray();
        Candidates.ItemsSource = rows;
        Candidates.SelectionChanged += (_, _) => UpdateCount();
        Candidates.SelectedIndex = rows.Length == 0 ? -1 : 0;
        ToggleSections.Visibility = writable && rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Apply.Visibility = writable && rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectAll.Visibility = writable && rows.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        Skipped.Visibility = plan.Skipped.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Skipped.Header = $"已跳过 {plan.Skipped.Length} 项 · 查看原因";
        Skipped.IsExpanded = rows.Length == 0;
        Reasons.ItemsSource = plan.Skipped;
        if (rows.Length == 0)
        {
            ReviewBody.Visibility = Visibility.Collapsed;
            MinHeight = 0;
            SizeToContent = SizeToContent.Height;
            Hint.Text = "没有可导入的文件，未写入 SD 卡。";
        }
        else if (!writable) Hint.Text = "本次仅预览，未写入 SD 卡。";
        UpdateCount();
    }

    private sealed class Row(CheatImport file, string heading, bool writable) : Observable
    {
        private bool included;
        private Section[]? sections;
        public string Heading => heading;
        public CheatImport File => file;
        public string Detail => $"{file.BuildId} · {file.Sections.Count} 项 · {(file.Enabled ? "启用" : "停用")}";
        public bool Writable => writable;
        public bool Included { get => included; set => Set(ref included, value); }
        public Section[] Sections => sections ??= file.Sections.Select((name, i) => new Section(name, writable && i != file.MasterIndex)).ToArray();
        public int OrdinaryCount => sections == null ? file.OrdinaryCount :
            sections.Count(s => s.Included) - (file.MasterIndex < 0 ? 0 : 1);
        public bool Valid => OrdinaryCount <= CheatManager.MaximumOrdinarySections && (OrdinaryCount > 0 || file.OrdinaryCount == 0);
        public CheatImport Result() => sections == null || sections.All(s => s.Included)
            ? file : file.SelectSections(sections.Select(s => s.Included).ToArray());
    }

    private sealed class Section(string name, bool editable) : Observable
    {
        private bool included = true;
        public string Name => name;
        public bool Editable => editable;
        public bool Included { get => included; set => Set(ref included, value); }
    }

    private void UpdateCount()
    {
        var count = rows.Count(row => row.Included);
        Count.Text = rows.Length == 0 ? "没有可导入的文件" : $"目标文件 · {count} / {rows.Length}";
        SelectAll.Content = count == rows.Length ? "取消全选" : "全选";
        var focus = Candidates.SelectedItem as Row;
        SectionCount.Text = focus == null ? "文件内容" : $"普通小节 · {focus.OrdinaryCount} / {focus.File.OrdinaryCount}";
        SectionCount.SetResourceReference(ForegroundProperty, focus?.Valid == false ? "Error" : "Text");
        ToggleSections.Content = focus?.OrdinaryCount > 0 ? "清空可选项" : "全选小节";
        Apply.IsEnabled = count > 0 && rows.All(row => !row.Included || row.Valid);
        Apply.Content = $"确认导入 {count} 份";
    }

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        var include = rows.Any(r => !r.Included);
        foreach (var row in rows) row.Included = include && row.Writable;
        UpdateCount();
    }

    private void OnInclude(object sender, RoutedEventArgs e)
    {
        Candidates.SelectedItem = ((CheckBox)sender).DataContext;
        UpdateCount();
    }

    private void OnSection(object sender, RoutedEventArgs e) => UpdateCount();

    private void OnToggleSections(object sender, RoutedEventArgs e)
    {
        if (Candidates.SelectedItem is not Row row) return;
        var include = row.OrdinaryCount == 0;
        foreach (var section in row.Sections.Where(s => s.Editable)) section.Included = include;
        UpdateCount();
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        SelectedFiles = rows.Where(row => row.Included && row.Writable).Select(row => row.Result()).ToArray();
        if (SelectedFiles.Length > 0) DialogResult = true;
    }
}
