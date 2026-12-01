using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Network.Core;
using ChatClientCore = Network.Core.ChatClient;

namespace Task3.ChatClient;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> _log = new();
    private readonly ChatClientCore _client = new();

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;

        _client.Log += message => OnUi(() => AddLog("Система", message));
        _client.MessageReceived += message => OnUi(() => AddLog("Сервер", message));
        _client.MessageSent += message => OnUi(() => AddLog("Клиент", message));
        _client.ConnectionChanged += connected => OnUi(() => UpdateConnectionState(connected));

        ModeBox.SelectionChanged += OnModeChanged;
    }

    private void AddLog(string source, string message)
    {
        _log.Add($"[{DateTime.Now:HH:mm:ss}] {source}: {message}");
        if (_log.Count > 0)
            LogList.ScrollIntoView(_log.Count - 1);
    }

    private static void OnUi(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }

    private void UpdateConnectionState(bool connected)
    {
        SendButton.IsEnabled = connected;
        ByeButton.IsEnabled = connected;
        DisconnectButton.IsEnabled = connected;
        ConnectButton.IsEnabled = !connected;
        HostBox.IsEnabled = !connected;
        PortBox.IsEnabled = !connected;
        ModeBox.IsEnabled = !connected;
        MessageBox.IsEnabled = connected;

        StatusText.Text = connected ? "Соединение установлено" : "Нет соединения";
    }

    private void OnModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        AddLog("Система", ModeBox.SelectedIndex == 1
            ? "Выбран режим компьютера: клиент будет отвечать автоматически."
            : "Выбран режим человека: сообщения вводит пользователь.");
    }

    private async void OnConnectClick(object? sender, RoutedEventArgs e)
    {
        var host = HostBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            AddLog("Ошибка", "Укажите IP-адрес или имя сервера.");
            return;
        }

        if (!int.TryParse(PortBox.Text, out var port) || port is < 1 or > 65535)
        {
            AddLog("Ошибка", "Укажите корректный порт (1–65535).");
            return;
        }

        var computerMode = ModeBox.SelectedIndex == 1;
        ConnectButton.IsEnabled = false;

        try
        {
            await _client.ConnectAsync(host, port, computerMode);
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
            ConnectButton.IsEnabled = true;
            StatusText.Text = "Нет соединения";
        }
    }

    private async void OnSendClick(object? sender, RoutedEventArgs e) => await SendCurrentMessageAsync();

    private async void OnInputKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Enter)
            return;

        e.Handled = true;
        await SendCurrentMessageAsync();
    }

    private async Task SendCurrentMessageAsync()
    {
        var text = MessageBox.Text?.Trim();
        if (string.IsNullOrEmpty(text))
            return;

        if (!_client.IsConnected)
        {
            AddLog("Ошибка", "Нет соединения с сервером.");
            return;
        }

        try
        {
            await _client.SendAsync(text);
            MessageBox.Text = string.Empty;
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
        }
    }

    private async void OnByeClick(object? sender, RoutedEventArgs e)
    {
        SendButton.IsEnabled = false;
        ByeButton.IsEnabled = false;
        DisconnectButton.IsEnabled = false;
        await _client.DisconnectAsync();
    }

    private async void OnDisconnectClick(object? sender, RoutedEventArgs e)
    {
        SendButton.IsEnabled = false;
        ByeButton.IsEnabled = false;
        DisconnectButton.IsEnabled = false;
        await _client.DisconnectAsync();
    }

    protected override async void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        await _client.DisposeAsync();
    }
}
