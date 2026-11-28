using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LiteConnect.Core.Models;
using LiteConnect.Core.Services;

namespace LiteConnect.App.Views;

/// <summary>
/// Dialog for managing and executing saved SSH <see cref="CommandSnippet"/> entries (Phase 2).
/// </summary>
public partial class SnippetsDialog : Window
{
    private readonly SnippetStore _store;
    private readonly List<CommandSnippet> _allSnippets;
    private CommandSnippet? _selected;

    public CommandSnippet? SelectedToExecute { get; private set; }
    public bool BroadcastToAll { get; private set; }

    public SnippetsDialog(SnippetStore store, bool hasActiveSsh, int connectedSshCount)
    {
        InitializeComponent();
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _allSnippets = _store.Load();

        BtnRunActive.IsEnabled = hasActiveSsh;
        BtnBroadcastAll.IsEnabled = connectedSshCount > 0;
        BtnBroadcastAll.Content = connectedSshCount > 0
            ? $"⚡ Broadcast to All SSH ({connectedSshCount})"
            : "⚡ Broadcast to All SSH";

        RefreshList();
        if (LstSnippets.Items.Count > 0)
            LstSnippets.SelectedIndex = 0;
    }

    private void RefreshList()
    {
        string query = TxtSearch.Text.Trim();
        var filtered = string.IsNullOrEmpty(query)
            ? _allSnippets
            : _allSnippets.Where(s =>
                s.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                s.Command.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        LstSnippets.ItemsSource = null;
        LstSnippets.ItemsSource = filtered;
    }

    private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshList();

    private void LstSnippets_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = LstSnippets.SelectedItem as CommandSnippet;
        if (_selected is null)
        {
            TxtName.Text = string.Empty;
            TxtCategory.Text = string.Empty;
            TxtCommand.Text = string.Empty;
            ChkAppendNewline.IsChecked = true;
            return;
        }

        TxtName.Text = _selected.Name;
        TxtCategory.Text = _selected.Category;
        TxtCommand.Text = _selected.Command;
        ChkAppendNewline.IsChecked = _selected.AppendNewline;
    }

    private void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        var item = new CommandSnippet
        {
            Name = "New Snippet",
            Category = "General",
            Command = string.Empty,
            AppendNewline = true
        };
        _allSnippets.Add(item);
        _store.Save(_allSnippets);
        RefreshList();
        LstSnippets.SelectedItem = item;
        TxtName.Focus();
        TxtName.SelectAll();
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtName.Text) || string.IsNullOrWhiteSpace(TxtCommand.Text))
            return;

        if (_selected is null)
        {
            _selected = new CommandSnippet();
            _allSnippets.Add(_selected);
        }

        _selected.Name = TxtName.Text.Trim();
        _selected.Category = string.IsNullOrWhiteSpace(TxtCategory.Text) ? "General" : TxtCategory.Text.Trim();
        _selected.Command = TxtCommand.Text;
        _selected.AppendNewline = ChkAppendNewline.IsChecked == true;

        _store.Save(_allSnippets);
        var current = _selected;
        RefreshList();
        LstSnippets.SelectedItem = current;
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
            return;

        _allSnippets.Remove(_selected);
        _store.Save(_allSnippets);
        _selected = null;
        RefreshList();
        if (LstSnippets.Items.Count > 0)
            LstSnippets.SelectedIndex = 0;
    }

    private void BtnRunActive_Click(object sender, RoutedEventArgs e) => ExecuteSelected(broadcast: false);

    private void BtnBroadcastAll_Click(object sender, RoutedEventArgs e) => ExecuteSelected(broadcast: true);

    private void LstSnippets_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (BtnRunActive.IsEnabled)
            ExecuteSelected(broadcast: false);
    }

    private void ExecuteSelected(bool broadcast)
    {
        if (string.IsNullOrWhiteSpace(TxtCommand.Text))
            return;

        SelectedToExecute = new CommandSnippet
        {
            Name = TxtName.Text.Trim(),
            Category = TxtCategory.Text.Trim(),
            Command = TxtCommand.Text,
            AppendNewline = ChkAppendNewline.IsChecked == true
        };
        BroadcastToAll = broadcast;
        DialogResult = true;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
