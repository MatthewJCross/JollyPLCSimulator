using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Globalization;
using System.Windows;
using JollyPLCRuntime;

namespace JollyPLCSimulator
{
    public partial class MainWindow
    {
        private TcpListener? externalListener;
        private CancellationTokenSource? externalCancel;

        private void ToggleExternalLink()
        {
            if (externalListener != null)
            {
                StopExternalLink();
                MessageBox.Show("Local PLC link stopped.");
                return;
            }

            try
            {
                var listener = new TcpListener(IPAddress.Loopback, 45000);
                listener.Start();
                externalListener = listener;
                externalCancel = new CancellationTokenSource();
                _ = ServeExternal(listener, externalCancel.Token);
                MessageBox.Show("Local PLC link: 127.0.0.1:45000\nGET name / SET name 0|1\nOne command per connection.");
            }
            catch (SocketException ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        private void StopExternalLink()
        {
            externalCancel?.Cancel();
            externalListener?.Stop();
            externalListener = null;
            externalCancel?.Dispose();
            externalCancel = null;
        }

        private async Task ServeExternal(TcpListener listener, CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(2000);
                    try
                    {
                        using var stream = client.GetStream();
                        var bytes = new List<byte>();
                        var buffer = new byte[1];
                        while (bytes.Count < 512 && await stream.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false) != 0 && buffer[0] != 10)
                            bytes.Add(buffer[0]);

                        string response = bytes.Count == 512 ? "ERR command too long" : ExternalCommand(Encoding.UTF8.GetString(bytes.ToArray()).Trim());
                        await stream.WriteAsync(Encoding.UTF8.GetBytes(response + "\n").AsMemory(), timeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    { 
                    }
                    catch (System.IO.IOException)
                    { 
                    }
                }
            }
            catch (OperationCanceledException)
            { 
            }
            catch (SocketException) when (token.IsCancellationRequested)
            { 
            }
            catch (ObjectDisposedException) when (token.IsCancellationRequested)
            {
            }
        }

        private string ExternalCommand(string command)
        {
            var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            lock (gate)
            {
                if (closing)
                    return "ERR closing";

                if (parts.Length == 2 && parts[0] == "GET")
                {
                    string name = parts[1];
                    if (runtime.BlockValues.TryGetValue(name, out double value))
                        return "OK " + value.ToString(CultureInfo.InvariantCulture);

                    if (!runtime.Values.ContainsKey(name) && !runtime.Numbers.ContainsKey(name) && !project.Variables.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                        return "ERR unknown variable";

                    return "OK " + runtime.ReadNumber(name).ToString(CultureInfo.InvariantCulture);
                }

                if (parts.Length == 3 && parts[0] == "SET" && (parts[2] == "0" || parts[2] == "1"))
                {
                    string name = parts[1];
                    // Only explicitly configured virtual inputs, never physical outputs.
                    if (!project.Inputs.Contains(name, StringComparer.OrdinalIgnoreCase) || project.Rungs.Concat(project.Tasks.SelectMany(t => t.Rungs)).Any(r => r.Output.Equals(name, StringComparison.OrdinalIgnoreCase)) || UserBindings("VAR_OUTPUT").Contains(name, StringComparer.OrdinalIgnoreCase) || AllInstructions().Any(i => i.QOutput.Equals(name, StringComparison.OrdinalIgnoreCase)) || project.Modules.SelectMany(m => m.Channels).Any(c => c.Output && c.Variable.Equals(name, StringComparison.OrdinalIgnoreCase)) || project.Variables.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && v.Type != PlcType.BOOL))
                        return "ERR not a virtual BOOL input";

                    runtime.WriteNumber(name, parts[2] == "1" ? 1 : 0, "BOOL");
                    return "OK";
                }

                return "ERR expected GET name or SET name 0|1";
            }
        }
    }
}
