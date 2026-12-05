using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace ColorSortHMI
{
    public partial class MainForm
    {
        private readonly NumericUpDown[] _timingInputs = new NumericUpDown[10];
        private Label _timingStatus = null!;
        private Button _timingRead = null!, _timingSave = null!;
        private bool _timingLoaded;
        private bool _timingPending;
        private void BuildTimingTab(TabPage tab)
        {
            tab.AutoScroll = true;
            var grid = new TableLayoutPanel { Location = new Point(20, 20), Width = 720, Height = 410, ColumnCount = 3, RowCount = 10, CellBorderStyle = TableLayoutPanelCellBorderStyle.Single };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
            for(int r=0;r<10;r++) grid.RowStyles.Add(new RowStyle(SizeType.Percent,10));
            Label L(string text) => new Label { Text=text, Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleLeft, Padding=new Padding(8,0,0,0) };
            void AddInput(int i,int row,int col,int min,int value)
            {
                var n=new NumericUpDown { Minimum=min, Maximum=5000, Increment=10, Value=value, Width=130, Anchor=AnchorStyles.Left, Enabled=false };
                _timingInputs[i]=n; grid.Controls.Add(n,col,row);
            }
            grid.Controls.Add(L("Mức tốc độ / Delay (ms)"),0,0); grid.Controls.Add(L("Servo 1 – Vàng"),1,0); grid.Controls.Add(L("Servo 2 – Xanh"),2,0);
            string[] names={"Chậm (600 Hz)","Trung bình (1200 Hz)","Nhanh (1800 Hz)"}; int[] defaults={500,300,150};
            for(int i=0;i<3;i++){grid.Controls.Add(L(names[i]),0,i+1);AddInput(i*2,i+1,1,0,defaults[i]);AddInput(i*2+1,i+1,2,0,defaults[i]);}
            grid.Controls.Add(L("Thời gian giữ lệnh đẩy (cả hai servo)"),0,4);AddInput(6,4,1,500,600);
            grid.Controls.Add(L("Thời gian chờ servo trở về (cả hai)"),0,5);AddInput(7,5,1,500,600);
            grid.Controls.Add(L("Khóa IR từ lúc servo bắt đầu đẩy (ms)"),0,6);AddInput(8,6,1,0,800);AddInput(9,6,2,0,800);
            _timingRead = new Button { Text="Đọc từ ESP32", Width=150, Height=32, Enabled=false };
            _timingSave = new Button { Text="Lưu vào ESP32", Width=150, Height=32, Enabled=false };
            _timingRead.Click += (_,_) => { if(_serial.SendCommand("GETCFG")) _timingStatus.Text="Đang đọc..."; };
            _timingSave.Click += (_,_) => SaveTiming();
            grid.Controls.Add(_timingRead,1,7);grid.Controls.Add(_timingSave,2,7);
            _timingStatus=L("Kết nối ESP32 để đọc thông số thực tế.");grid.Controls.Add(_timingStatus,0,8);grid.SetColumnSpan(_timingStatus,3);
            var note=L("Chỉ lưu khi băng tải dừng và servo đã về HOME. Thông số lưu trong NVS.");grid.Controls.Add(note,0,9);grid.SetColumnSpan(note,3);
            tab.Controls.Add(grid);
            tab.Controls.Add(new Label { Location=new Point(20,445), Size=new Size(740,78), Text="Servo nhận lệnh góc trực tiếp (không nội suy làm chậm). Thời gian đẩy/về không phải tốc độ cơ khí.\nDelay tính từ cạnh IR đến lệnh đẩy; khóa IR bắt đầu khi servo đẩy và mở khi IR đã thông.\nSau STOP, lấy vật còn trên băng tải ra trước khi START lại." });
        }
        private void ResetTimingConnection(bool connected)
        {
            _timingLoaded=false;_timingPending=false;
            _timingRead.Enabled=connected;_timingSave.Enabled=false;
            foreach(var n in _timingInputs)n.Enabled=false;
            _timingStatus.Text=connected?"Đang chờ thông số ESP32...":"Chưa kết nối ESP32.";
            if(connected)_serial.SendCommand("GETCFG");
        }
        private void SaveTiming()
        {
            if(!_serial.IsConnected||!_timingLoaded||_timingPending)return;
            if(_isConveyorRunning){_timingStatus.Text="Nhấn STOP vật lý trước khi lưu.";return;}
            string cmd="SETCFG:"+string.Join(",",_timingInputs.Select(n=>((int)n.Value).ToString(CultureInfo.InvariantCulture)));
            _timingPending=true;_timingSave.Enabled=false;_timingRead.Enabled=false;_timingStatus.Text="Đang chờ xác nhận lưu...";
            if(!_serial.SendCommand(cmd)){_timingPending=false;_timingStatus.Text="Không gửi được cấu hình.";_timingRead.Enabled=_timingSave.Enabled=_serial.IsConnected;}
        }
        private bool HandleTimingReply(string line)
        {
            if(line.StartsWith("CFG:",StringComparison.Ordinal))
            {
                var tokens=line.Substring(4).Split(',');var values=new int[10];
                if(tokens.Length!=10)return true;
                for(int i=0;i<10;i++)if(!int.TryParse(tokens[i],NumberStyles.None,CultureInfo.InvariantCulture,out values[i])||values[i]<(i==6||i==7?500:0)||values[i]>5000)return true;
                RunOnUi(()=>{if(!_serial.IsConnected)return;for(int i=0;i<10;i++){_timingInputs[i].Value=values[i];_timingInputs[i].Enabled=true;}_timingLoaded=true;_timingPending=false;_timingRead.Enabled=_timingSave.Enabled=true;_timingStatus.Text="Đã đồng bộ thông số từ ESP32.";});return true;
            }
            if(line=="ACK:CFG"){AppendLog("ESP32 đã lưu cấu hình NVS.",Color.LightGreen);return true;}
            if(line.StartsWith("ERR:CFG_",StringComparison.Ordinal))
            {
                RunOnUi(()=>{_timingPending=false;_timingRead.Enabled=_serial.IsConnected;_timingSave.Enabled=_serial.IsConnected&&_timingLoaded;_timingStatus.Text=line switch {"ERR:CFG_STOP_FIRST"=>"Dừng băng tải và chờ servo về HOME.","ERR:CFG_SAVE_FAILED"=>"Lỗi lưu NVS, chưa áp dụng thông số.",_=>"Thông số không hợp lệ."};});return true;
            }
            return false;
        }
    }
}
