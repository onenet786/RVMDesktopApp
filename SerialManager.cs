using System;
using System.Diagnostics;
using System.IO.Ports;

namespace RVMDesktopApp;

public class SerialManager : IDisposable
{
    private readonly object _portLock = new();
    private SerialPort? _port;

    public event Action<string>? DataReceived;
    public event Action<Exception>? ErrorReceived;

    public bool IsConnected
    {
        get
        {
            lock (_portLock)
            {
                return _port?.IsOpen == true;
            }
        }
    }

    public void Connect(string port, int baudRate = 9600)
    {
        lock (_portLock)
        {
            Disconnect();

            _port = new SerialPort(port, baudRate)
            {
                NewLine = "\n",
                ReadTimeout = 2000,
                WriteTimeout = 500
            };

            _port.DataReceived += OnDataReceived;
            _port.Open();
        }
    }

    public void SendCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return;
        }

        lock (_portLock)
        {
            if (_port?.IsOpen == true)
            {
                try
                {
                    _port.WriteLine(command);
                }
                catch (Exception ex)
                {
                    ReportError(ex);
                }
            }
        }
    }

    public void Disconnect()
    {
        lock (_portLock)
        {
            if (_port == null)
            {
                return;
            }

            try
            {
                _port.DataReceived -= OnDataReceived;
                if (_port.IsOpen)
                {
                    _port.Close();
                }
                _port.Dispose();
            }
            catch (Exception ex)
            {
                ReportError(ex);
            }
            finally
            {
                _port = null;
            }
        }
    }

    public void Dispose()
    {
        Disconnect();
        GC.SuppressFinalize(this);
    }

    private void OnDataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        try
        {
            string? line;

            lock (_portLock)
            {
                if (_port?.IsOpen != true)
                {
                    return;
                }

                line = _port.ReadLine()?.Trim();
            }

            if (!string.IsNullOrEmpty(line))
            {
                DataReceived?.Invoke(line);
            }
        }
        catch (TimeoutException)
        {
            // Expected if a partial line arrives before the newline.
        }
        catch (Exception ex)
        {
            ReportError(ex);
        }
    }

    private void ReportError(Exception ex)
    {
        Debug.WriteLine($"SerialManager error: {ex}");
        ErrorReceived?.Invoke(ex);
    }
}