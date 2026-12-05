using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
namespace ColorSortHMI.Services
{
    public class SerialController : IDisposable
    {
        private TcpClient? _client;
        private StreamWriter? _writer;
        private readonly object _gate = new();
        public bool IsConnected => _client != null && _writer != null;
        public string? PortName { get; private set; }
        public event Action<string>? LineReceived, LineSent, ErrorOccurred;
        public event Action<bool>? ConnectionChanged;
        public static string[] GetAvailablePorts() => Array.Empty<string>();
        public bool Connect(string portName, int baudRate = 115200)
        {
            Disconnect();
            var c = new TcpClient();
            try {
                c.ConnectAsync(portName.Trim(),5000).WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
                c.NoDelay=true; c.SendTimeout=1000;
                lock(_gate){_client=c;_writer=new StreamWriter(c.GetStream(),new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"};PortName=portName;}
                ConnectionChanged?.Invoke(true); _=ReadLoop(c); return true;
            } catch(Exception ex){c.Dispose();Disconnect();ErrorOccurred?.Invoke(ex.Message);return false;}
        }
        private async Task ReadLoop(TcpClient c){try{using var reader=new StreamReader(c.GetStream());while(await reader.ReadLineAsync() is string line){if(_client!=c)break;LineReceived?.Invoke(line.Trim());}}catch(Exception ex){if(_client==c)ErrorOccurred?.Invoke(ex.Message);}finally{Close(c);}}
        private void Close(TcpClient? expected){lock(_gate){if(_client==null || _client!=expected)return;_client.Dispose();_client=null;_writer=null;PortName=null;}ConnectionChanged?.Invoke(false);}
        public void Disconnect(){Close(_client);}
        public bool SendCommand(string command){TcpClient? c=null;try{lock(_gate){c=_client;if(c==null || _writer==null)return false;_writer.WriteLine(command);}LineSent?.Invoke(command);return true;}catch(Exception ex){Close(c);ErrorOccurred?.Invoke(ex.Message);return false;}}
        public void Dispose()=>Disconnect();
    }
}
