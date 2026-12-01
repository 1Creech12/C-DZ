using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Network.Core;
using EchoClientCore = Network.Core.EchoClient;

namespace Task1.EchoClient;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> _log = new();
    private readonly EchoClientCore _client = new();

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;
        _client.Log += message => OnUi(() => AddLog("Клиент", message));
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

    private async void OnConnectClick(object? sender, RoutedEventArgs e)
    {
        var host = HostBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            AddLog("Ошибка", "Укажите IP-адрес или имя сервера.");
            return;
        }

        if (!TryReadPort(out var port))
            return;

        ConnectButton.IsEnabled = false;

        try
        {
            await _client.ConnectAsync(host, port);

            SendButton.IsEnabled = true;
            DisconnectButton.IsEnabled = true;
            HostBox.IsEnabled = false;
            PortBox.IsEnabled = false;
            StatusText.Text = $"Подключено к {host}:{port}";
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
            ConnectButton.IsEnabled = true;
            StatusText.Text = "Нет соединения";
        }
    }

    private async void OnSendClick(object? sender, RoutedEventArgs e)
    {
        var message = MessageBox.Text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(message))
        {
            AddLog("Ошибка", "Введите сообщение.");
            return;
        }

        if (!_client.IsConnected)
        {
            AddLog("Ошибка", "Сначала подключитесь к серверу.");
            return;
        }

        SendButton.IsEnabled = false;
        AddLog("Клиент", $"Отправлено: {message}");

        try
        {
            var reply = await _client.SendAsync(message);
            AddLog("Сервер", $"Получено: {reply}");
        }
        catch (Exception ex)
        {
            AddLog("Ошибка", ex.Message);
            await ResetConnectionUi();
        }
        finally
        {
            if (_client.IsConnected)
                SendButton.IsEnabled = true;
        }
    }

    private async void OnDisconnectClick(object? sender, RoutedEventArgs e)
    {
        DisconnectButton.IsEnabled = false;
        await _client.DisconnectAsync();
        await ResetConnectionUi();
    }

    private Task ResetConnectionUi()
    {
        SendButton.IsEnabled = false;
        DisconnectButton.IsEnabled = false;
        ConnectButton.IsEnabled = true;
        HostBox.IsEnabled = true;
        PortBox.IsEnabled = true;
        StatusText.Text = "Нет соединения";
        return Task.CompletedTask;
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
        await _client.DisposeAsync();
    }
}
