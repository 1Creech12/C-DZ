using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Network.Core;
using EchoServerCore = Network.Core.EchoServer;

namespace Task1.EchoServer;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<string> _log = new();
    private readonly EchoServerCore _server = new();

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _log;
        _server.Log += message => OnUi(() => AddLog("Сервер", message));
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
            StatusText.Text = $"Сервер работает на порту {port}";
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
            StatusText.Text = "Сервер не запущен";
        }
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
