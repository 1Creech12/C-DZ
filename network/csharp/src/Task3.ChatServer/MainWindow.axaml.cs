using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Network.Core;
using ChatServerCore = Network.Core.ChatServer;

namespace Task3.ChatServer;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> _log = new();
    private readonly ChatServerCore _server = new();

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;

        _server.Log += message => OnUi(() => AddLog("Система", message));
        _server.MessageReceived += message => OnUi(() => AddLog("Клиент", message));
        _server.MessageSent += message => OnUi(() => AddLog("Сервер", message));
        _server.ConnectionChanged += connected => OnUi(() => UpdateConnectionState(connected));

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

        if (!_server.IsRunning)
            StatusText.Text = "Сервер не запущен";
        else
            StatusText.Text = connected ? "Клиент подключён" : "Ожидание клиента";
    }

    private void OnModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        _server.ComputerMode = ModeBox.SelectedIndex == 1;
        AddLog("Система", _server.ComputerMode
            ? "Режим сервера: компьютер (автоматические ответы)."
            : "Режим сервера: человек (ответы вводит пользователь).");
    }

    private void OnStartClick(object? sender, RoutedEventArgs e)
    {
        if (!TryReadPort(out var port))
            return;

        try
        {
            _server.Start(port);

            StartButton.IsEnabled = false;
            StopButton.IsEnabled = true;
            PortBox.IsEnabled = false;
            StatusText.Text = "Ожидание клиента";
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
        }
    }

    private async void OnStopClick(object? sender, RoutedEventArgs e)
    {
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = false;

        try
        {
            await _server.StopAsync();
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
        }
        finally
        {
            StartButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            PortBox.IsEnabled = true;
            SendButton.IsEnabled = false;
            ByeButton.IsEnabled = false;
            StatusText.Text = "Сервер не запущен";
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

        try
        {
            if (await _server.SendAsync(text))
                MessageBox.Text = string.Empty;
            else
                AddLog("Ошибка", "Клиент ещё не подключён.");
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
        }
    }

    private async void OnByeClick(object? sender, RoutedEventArgs e)
    {
        ByeButton.IsEnabled = false;
        SendButton.IsEnabled = false;
        await _server.DisconnectAsync();
    }

    private bool TryReadPort(out int port)
    {
        if (int.TryParse(PortBox.Text, out port) && port is >= 1 and <= 65535)
            return true;

        AddLog("Ошибка", "Укажите корректный порт (1–65535).");
        port = 0;
        return false;
    }

    protected override async void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        await _server.DisposeAsync();
    }
}
