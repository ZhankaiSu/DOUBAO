using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Storage;
using ZXing;
using ZXing.SkiaSharp;
using SkiaSharp;

namespace MauiApp1
{
    public partial class MainPage : ContentPage
    {
        // Socket连接相关
        private bool isConnected = false;
        private Socket? currentSocket = null;
        private readonly object socketLock = new();
        private string? lastScannedText = null;
        private byte[]? lastScannedBytes = null;

        public MainPage()
        {
            InitializeComponent();
            UpdateConnectionStatus();

            // 设置默认功能码选择
            var functionCodePicker = this.FindByName<Picker>("FunctionCodePicker");
            if (functionCodePicker != null && functionCodePicker.Items.Count > 0)
            {
                functionCodePicker.SelectedIndex = 0;
            }

            UpdatePreview();
        }

        // 更新连接状态显示
        private void UpdateConnectionStatus()
        {
            var statusLabel = this.FindByName<Label>("ConnectionStatusLabel");
            if (statusLabel != null)
            {
                statusLabel.Text = isConnected ? "✅ 已连接" : "❌ 未连接";
                statusLabel.TextColor = isConnected ? Colors.Green : Colors.Red;
            }
        }

        // 更新数据预览
        private void UpdatePreview()
        {
            var previewLabel = this.FindByName<Label>("PreviewLabel");
            if (previewLabel != null)
            {
                var startDelimiterEntry = this.FindByName<Entry>("StartDelimiterEntry");
                var startDelimiter = startDelimiterEntry?.Text ?? "STX";

                // 获取功能码（两位数）
                string functionCode = "01";
                var functionCodePicker = this.FindByName<Picker>("FunctionCodePicker");
                if (functionCodePicker?.SelectedItem != null)
                {
                    var selectedItem = functionCodePicker.SelectedItem.ToString();
                    if (!string.IsNullOrEmpty(selectedItem) && selectedItem.Length >= 2)
                    {
                        functionCode = selectedItem.Substring(0, 2);
                    }
                }

                // 获取数据长度（两位数）
                var dataLengthEntry = this.FindByName<Entry>("DataLengthEntry");
                var dataLength = dataLengthEntry?.Text ?? "08";

                var scanText = lastScannedText ?? "[扫码内容]";
                var dataSeparatorEntry = this.FindByName<Entry>("DataSeparatorEntry");
                var separator = dataSeparatorEntry?.Text ?? ",";
                var numberEntry = this.FindByName<Entry>("NumberEntry");
                var numberText = numberEntry?.Text ?? "0";
                var endDelimiterEntry = this.FindByName<Entry>("EndDelimiterEntry");
                var endDelimiter = endDelimiterEntry?.Text ?? "ETX";
                var addNewLineSwitch = this.FindByName<Microsoft.Maui.Controls.Switch>("AddNewLineSwitch");
                var addNewLine = addNewLineSwitch?.IsToggled ?? true;

                if (!int.TryParse(numberText, out int numberValue))
                    numberValue = 0;

                // 计算数据部分的总长度（扫码内容 + 分隔符 + 数字）
                var dataPart = $"{scanText}{separator}{numberValue}";
                var dataPartBytes = Encoding.UTF8.GetBytes(dataPart);
                var actualLength = dataPartBytes.Length.ToString("D2"); // 格式化为两位数

                string preview = $"{startDelimiter}{functionCode}{dataLength}{scanText}{separator}{numberValue}{endDelimiter}";

                if (addNewLine)
                {
                    preview += "\\r\\n";
                }

                // 显示实际长度和用户输入长度的对比
                previewLabel.Text = $"数据格式:\n{preview}\n\n数据部分实际长度: {actualLength} 字节\n用户设置长度: {dataLength} 字节\n状态: {(dataLength == actualLength ? "✅ 匹配" : "⚠️ 不匹配")}";
            }
        }

        // 连接到服务器
        private async Task<bool> ConnectToServerAsync()
        {
            var ip = this.FindByName<Entry>("IpEntry")?.Text?.Trim();
            var portText = this.FindByName<Entry>("PortEntry")?.Text?.Trim();

            if (string.IsNullOrWhiteSpace(ip) || !int.TryParse(portText, out var port) || port < 1 || port > 65535)
            {
                await DisplayAlert("错误", "请输入有效的IP地址和端口(1-65535)", "确定");
                return false;
            }

            try
            {
                DisconnectFromServer(); // 先断开现有连接

                lock (socketLock)
                {
                    currentSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                    currentSocket.SendTimeout = 5000;
                    currentSocket.ReceiveTimeout = 5000;
                }

                // 异步连接
                var connectTask = currentSocket!.ConnectAsync(ip, port);
                var timeoutTask = Task.Delay(5000);

                if (await Task.WhenAny(connectTask, timeoutTask) == timeoutTask)
                {
                    await DisplayAlert("错误", "连接超时，请检查服务器地址和端口", "确定");
                    return false;
                }

                await connectTask; // 确保连接完成

                isConnected = currentSocket.Connected;
                UpdateConnectionStatus();

                // 更新状态标签
                var statusLabel = this.FindByName<Label>("TcpStatusLabel");
                if (statusLabel != null)
                {
                    statusLabel.Text = $"已连接到 {ip}:{port}";
                    statusLabel.TextColor = Colors.Green;
                }

                return true;
            }
            catch (Exception ex)
            {
                await DisplayAlert("连接错误", $"连接失败: {ex.Message}", "确定");
                return false;
            }
        }

        // 断开连接
        private void DisconnectFromServer()
        {
            lock (socketLock)
            {
                if (currentSocket != null)
                {
                    try
                    {
                        if (currentSocket.Connected)
                            currentSocket.Shutdown(SocketShutdown.Both);
                    }
                    catch { }

                    try { currentSocket.Close(); } catch { }
                    currentSocket = null;
                }
            }

            isConnected = false;
            UpdateConnectionStatus();
        }

        // 连接/断开按钮点击事件
        private async void OnToggleConnectionClicked(object? sender, EventArgs e)
        {
            var connectBtn = this.FindByName<Button>("ConnectButton");

            if (!isConnected)
            {
                // 尝试连接
                if (await ConnectToServerAsync() && connectBtn != null)
                {
                    connectBtn.Text = "断开连接";
                    connectBtn.BackgroundColor = Colors.Red;
                }
            }
            else
            {
                // 断开连接
                DisconnectFromServer();
                if (connectBtn != null)
                {
                    connectBtn.Text = "连接服务器";
                    connectBtn.BackgroundColor = Colors.Green;
                }

                // 更新状态标签
                var statusLabel = this.FindByName<Label>("TcpStatusLabel");
                if (statusLabel != null)
                {
                    statusLabel.Text = "已断开连接";
                    statusLabel.TextColor = Colors.Red;
                }
            }
        }

        // 扫码按钮点击事件
        private async void OnScanBarcodeClicked(object? sender, EventArgs e)
        {
            try
            {
                var scanLabel = this.FindByName<Label>("ScanResultLabel");
                var hexLabel = this.FindByName<Label>("ScanHexLabel");

                // 检查和请求摄像头权限
                var status = await Permissions.CheckStatusAsync<Permissions.Camera>();
                if (status != PermissionStatus.Granted)
                {
                    status = await Permissions.RequestAsync<Permissions.Camera>();
                }

                if (status != PermissionStatus.Granted)
                {
                    if (scanLabel != null) scanLabel.Text = "需要摄像头权限以扫描条码";
                    await DisplayAlert("权限错误", "需要摄像头权限以扫描条码", "确定");
                    return;
                }

                // 拍照
                var photo = await MediaPicker.CapturePhotoAsync();
                if (photo == null)
                {
                    if (scanLabel != null) scanLabel.Text = "未拍照";
                    return;
                }

                using var stream = await photo.OpenReadAsync();

                // 解码图像到SKBitmap
                using var managedStream = new SKManagedStream(stream);
                using var bitmap = SKBitmap.Decode(managedStream);
                if (bitmap == null)
                {
                    if (scanLabel != null) scanLabel.Text = "无法读取照片";
                    await DisplayAlert("错误", "无法读取照片", "确定");
                    return;
                }

                // 准备ZXing亮度源和解码
                var source = new SKBitmapLuminanceSource(bitmap);
                var binarizer = new ZXing.Common.HybridBinarizer(source);
                var binaryBitmap = new ZXing.BinaryBitmap(binarizer);
                var reader = new MultiFormatReader();
                var result = reader.decode(binaryBitmap);

                var text = result?.Text ?? "未检测到条码";

                if (scanLabel != null)
                {
                    scanLabel.Text = $"扫码结果: {text}";
                    scanLabel.TextColor = Colors.Blue;
                }

                // 保存扫描结果（原始文本和字节）
                if (!string.IsNullOrWhiteSpace(result?.Text))
                {
                    lastScannedText = result.Text;
                    lastScannedBytes = Encoding.UTF8.GetBytes(result.Text);

                    // 显示十六进制格式
                    if (hexLabel != null)
                    {
                        hexLabel.Text = $"扫码内容十六进制: {BitConverter.ToString(lastScannedBytes).Replace("-", " ")}";
                    }

                    UpdatePreview(); // 更新预览
                }
            }
            catch (Exception ex)
            {
                var scanLabel = this.FindByName<Label>("ScanResultLabel");
                if (scanLabel != null) scanLabel.Text = $"扫码失败: {ex.Message}";
                await DisplayAlert("扫码错误", $"扫码失败: {ex.Message}", "确定");
            }
        }

        // 发送数据按钮点击事件
        private async void OnSendDataClicked(object? sender, EventArgs e)
        {
            // 检查连接
            if (!isConnected || currentSocket == null || !currentSocket.Connected)
            {
                await DisplayAlert("错误", "请先连接到服务器", "确定");
                return;
            }

            // 获取要发送的数字
            var numberEntry = this.FindByName<Entry>("NumberEntry");
            if (numberEntry == null || string.IsNullOrWhiteSpace(numberEntry.Text))
            {
                await DisplayAlert("错误", "请输入要发送的数值", "确定");
                return;
            }

            // 验证是否为有效数字
            if (!int.TryParse(numberEntry.Text, out int numericValue))
            {
                await DisplayAlert("错误", "请输入有效的数字", "确定");
                return;
            }

            // 发送增强格式数据
            await SendEnhancedDataAsync(numericValue);
        }

        // 发送增强格式数据（起始符 + 功能码 + 数据长度 + 条码数据 + 分隔符 + 数字 + 结束符）
        private async Task SendEnhancedDataAsync(int numericValue)
        {
            try
            {
                // 获取格式参数
                var startDelimiterEntry = this.FindByName<Entry>("StartDelimiterEntry");
                var startDelimiter = startDelimiterEntry?.Text ?? "STX";

                var dataSeparatorEntry = this.FindByName<Entry>("DataSeparatorEntry");
                var separator = dataSeparatorEntry?.Text ?? ",";

                var endDelimiterEntry = this.FindByName<Entry>("EndDelimiterEntry");
                var endDelimiter = endDelimiterEntry?.Text ?? "ETX";

                var addNewLineSwitch = this.FindByName<Microsoft.Maui.Controls.Switch>("AddNewLineSwitch");
                var addNewLine = addNewLineSwitch?.IsToggled ?? true;

                // 获取功能码（两位数）
                string functionCode = "01";
                var functionCodePicker = this.FindByName<Picker>("FunctionCodePicker");
                if (functionCodePicker?.SelectedItem != null)
                {
                    var selectedItem = functionCodePicker.SelectedItem.ToString();
                    if (!string.IsNullOrEmpty(selectedItem) && selectedItem.Length >= 2)
                    {
                        functionCode = selectedItem.Substring(0, 2);
                    }
                }

                // 获取数据长度（两位数，如果用户输入不是两位数，格式化为两位数）
                var dataLengthEntry = this.FindByName<Entry>("DataLengthEntry");
                var dataLengthText = dataLengthEntry?.Text ?? "08";
                if (!int.TryParse(dataLengthText, out int dataLengthValue))
                {
                    dataLengthValue = 8;
                }
                // 确保数据长度是两位数
                var dataLength = dataLengthValue.ToString("D2");

                // 构建数据包
                byte[] dataPacket;

                if (lastScannedBytes != null && lastScannedBytes.Length > 0)
                {
                    // 有扫码内容：起始符 + 功能码 + 数据长度 + 扫码内容 + 分隔符 + 数字 + 结束符
                    var startBytes = Encoding.UTF8.GetBytes(startDelimiter);
                    var functionBytes = Encoding.UTF8.GetBytes(functionCode);
                    var lengthBytes = Encoding.UTF8.GetBytes(dataLength);
                    var separatorBytes = Encoding.UTF8.GetBytes(separator);
                    var numberBytes = Encoding.UTF8.GetBytes(numericValue.ToString());
                    var endBytes = Encoding.UTF8.GetBytes(endDelimiter);

                    // 计算总长度
                    int totalLength = startBytes.Length + functionBytes.Length + lengthBytes.Length +
                                     lastScannedBytes.Length + separatorBytes.Length +
                                     numberBytes.Length + endBytes.Length;

                    dataPacket = new byte[totalLength];
                    int offset = 0;

                    // 复制起始符
                    Array.Copy(startBytes, 0, dataPacket, offset, startBytes.Length);
                    offset += startBytes.Length;

                    // 复制功能码
                    Array.Copy(functionBytes, 0, dataPacket, offset, functionBytes.Length);
                    offset += functionBytes.Length;

                    // 复制数据长度
                    Array.Copy(lengthBytes, 0, dataPacket, offset, lengthBytes.Length);
                    offset += lengthBytes.Length;

                    // 复制扫码内容
                    Array.Copy(lastScannedBytes, 0, dataPacket, offset, lastScannedBytes.Length);
                    offset += lastScannedBytes.Length;

                    // 复制分隔符
                    Array.Copy(separatorBytes, 0, dataPacket, offset, separatorBytes.Length);
                    offset += separatorBytes.Length;

                    // 复制数字
                    Array.Copy(numberBytes, 0, dataPacket, offset, numberBytes.Length);
                    offset += numberBytes.Length;

                    // 复制结束符
                    Array.Copy(endBytes, 0, dataPacket, offset, endBytes.Length);
                }
                else
                {
                    // 没有扫码内容：起始符 + 功能码 + 数据长度 + 分隔符 + 数字 + 结束符
                    var startBytes = Encoding.UTF8.GetBytes(startDelimiter);
                    var functionBytes = Encoding.UTF8.GetBytes(functionCode);
                    var lengthBytes = Encoding.UTF8.GetBytes(dataLength);
                    var separatorBytes = Encoding.UTF8.GetBytes(separator);
                    var numberBytes = Encoding.UTF8.GetBytes(numericValue.ToString());
                    var endBytes = Encoding.UTF8.GetBytes(endDelimiter);

                    // 计算总长度
                    int totalLength = startBytes.Length + functionBytes.Length + lengthBytes.Length +
                                     separatorBytes.Length + numberBytes.Length + endBytes.Length;

                    dataPacket = new byte[totalLength];
                    int offset = 0;

                    // 复制起始符
                    Array.Copy(startBytes, 0, dataPacket, offset, startBytes.Length);
                    offset += startBytes.Length;

                    // 复制功能码
                    Array.Copy(functionBytes, 0, dataPacket, offset, functionBytes.Length);
                    offset += functionBytes.Length;

                    // 复制数据长度
                    Array.Copy(lengthBytes, 0, dataPacket, offset, lengthBytes.Length);
                    offset += lengthBytes.Length;

                    // 复制分隔符
                    Array.Copy(separatorBytes, 0, dataPacket, offset, separatorBytes.Length);
                    offset += separatorBytes.Length;

                    // 复制数字
                    Array.Copy(numberBytes, 0, dataPacket, offset, numberBytes.Length);
                    offset += numberBytes.Length;

                    // 复制结束符
                    Array.Copy(endBytes, 0, dataPacket, offset, endBytes.Length);
                }

                // 如果需要换行符，添加到末尾
                if (addNewLine)
                {
                    var newLineBytes = Encoding.UTF8.GetBytes("\r\n");
                    var finalPacket = new byte[dataPacket.Length + newLineBytes.Length];
                    Array.Copy(dataPacket, 0, finalPacket, 0, dataPacket.Length);
                    Array.Copy(newLineBytes, 0, finalPacket, dataPacket.Length, newLineBytes.Length);
                    dataPacket = finalPacket;
                }

                // 发送数据
                var bytesSent = await SendBytesAsync(dataPacket);

                if (bytesSent > 0)
                {
                    // 记录发送日志
                    await LogSendEvent($"✅ 发送成功 - 增强格式数据", dataPacket);

                    // 更新状态
                    var statusLabel = this.FindByName<Label>("TcpStatusLabel");
                    if (statusLabel != null)
                    {
                        statusLabel.Text = $"发送成功: {bytesSent} 字节";
                        statusLabel.TextColor = Colors.Green;
                    }
                }
                else
                {
                    await DisplayAlert("错误", "发送失败", "确定");
                }
            }
            catch (Exception ex)
            {
                await LogSendEvent($"❌ 发送失败: {ex.Message}", null);
                await DisplayAlert("发送错误", $"发送失败: {ex.Message}", "确定");
                DisconnectFromServer();
            }
        }

        // 发送字节数据
        private async Task<int> SendBytesAsync(byte[] bytes)
        {
            lock (socketLock)
            {
                if (currentSocket == null || !currentSocket.Connected)
                    return 0;

                try
                {
                    return currentSocket.Send(bytes);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Socket发送错误: {ex.Message}");
                    DisconnectFromServer();
                    return 0;
                }
            }
        }

        // 加减按钮点击事件
        private void OnAddClicked(object sender, EventArgs e)
        {
            var entry = this.FindByName<Entry>("NumberEntry");
            if (entry == null) return;

            if (!int.TryParse(entry.Text, out var value))
                value = 0;

            value++;
            entry.Text = value.ToString();

            // 更新数值显示
            UpdateNumberHexLabel(value);
            UpdatePreview();
        }

        private void OnSubtractClicked(object sender, EventArgs e)
        {
            var entry = this.FindByName<Entry>("NumberEntry");
            if (entry == null) return;

            if (!int.TryParse(entry.Text, out var value))
                value = 0;

            value--;
            entry.Text = value.ToString();

            // 更新数值显示
            UpdateNumberHexLabel(value);
            UpdatePreview();
        }

        // 更新数值十六进制显示
        private void UpdateNumberHexLabel(int value)
        {
            var hexLabel = this.FindByName<Label>("NumberHexLabel");
            if (hexLabel != null)
            {
                hexLabel.Text = $"当前数值: {value} (0x{value:X8})";
            }
        }

        // 清除日志按钮点击事件
        private void OnClearLogClicked(object sender, EventArgs e)
        {
            var sentEditor = this.FindByName<Editor>("SentDataEditor");
            if (sentEditor != null)
            {
                sentEditor.Text = "";
            }
        }

        // 记录发送事件
        private async Task LogSendEvent(string message, byte[]? data)
        {
            var sentEditor = this.FindByName<Editor>("SentDataEditor");
            if (sentEditor != null)
            {
                var timestamp = DateTime.Now.ToString("HH:mm:ss");
                var logEntry = $"[{timestamp}] {message}\n";

                if (data != null)
                {
                    // 显示实际发送的数据
                    var dataString = Encoding.UTF8.GetString(data).Replace("\r\n", "\\r\\n");
                    var hexString = BitConverter.ToString(data).Replace("-", " ");

                    logEntry += $"  数据内容: {dataString}\n";
                    logEntry += $"  数据长度: {data.Length} 字节\n";
                    logEntry += $"  十六进制: {hexString}\n";

                    // 显示数据解析
                    logEntry += $"  数据解析:\n";

                    // 起始符
                    var startDelimiterEntry = this.FindByName<Entry>("StartDelimiterEntry");
                    var startDelimiter = startDelimiterEntry?.Text ?? "STX";
                    logEntry += $"    - 起始符: {startDelimiter}\n";

                    // 功能码
                    string functionCode = "01";
                    var functionCodePicker = this.FindByName<Picker>("FunctionCodePicker");
                    if (functionCodePicker?.SelectedItem != null)
                    {
                        var selectedItem = functionCodePicker.SelectedItem.ToString();
                        if (!string.IsNullOrEmpty(selectedItem))
                        {
                            if (selectedItem.Length >= 2)
                            {
                                functionCode = selectedItem.Substring(0, 2);
                            }
                            logEntry += $"    - 功能码: {functionCode} ({selectedItem})\n";
                        }
                    }

                    // 数据长度
                    var dataLengthEntry = this.FindByName<Entry>("DataLengthEntry");
                    var dataLength = dataLengthEntry?.Text ?? "08";
                    logEntry += $"    - 数据长度: {dataLength}\n";

                    // 扫码内容
                    if (lastScannedBytes != null && lastScannedBytes.Length > 0)
                    {
                        var scannedText = lastScannedText ?? "";
                        logEntry += $"    - 扫码内容: {scannedText} ({lastScannedBytes.Length}字节)\n";
                    }

                    // 分隔符
                    var dataSeparatorEntry = this.FindByName<Entry>("DataSeparatorEntry");
                    var separator = dataSeparatorEntry?.Text ?? ",";
                    logEntry += $"    - 分隔符: '{separator}'\n";

                    // 数字部分
                    var numberEntry = this.FindByName<Entry>("NumberEntry");
                    int numValue = 0;
                    if (numberEntry != null && int.TryParse(numberEntry.Text, out int parsedValue))
                    {
                        numValue = parsedValue;
                        logEntry += $"    - 数字部分: {numValue}\n";
                    }
                    else
                    {
                        logEntry += $"    - 数字部分: 无效或未输入 (使用默认值 0)\n";
                    }

                    // 结束符
                    var endDelimiterEntry = this.FindByName<Entry>("EndDelimiterEntry");
                    var endDelimiter = endDelimiterEntry?.Text ?? "ETX";
                    logEntry += $"    - 结束符: {endDelimiter}\n";

                    // 换行符
                    var addNewLineSwitch = this.FindByName<Microsoft.Maui.Controls.Switch>("AddNewLineSwitch");
                    var addNewLine = addNewLineSwitch?.IsToggled ?? true;
                    logEntry += $"    - 换行符: {(addNewLine ? "已添加" : "未添加")}\n";

                    // 计算实际数据部分长度
                    var scannedTextForLength = lastScannedText ?? "";
                    var dataPart = $"{scannedTextForLength}{separator}{numValue}";
                    var dataPartBytes = Encoding.UTF8.GetBytes(dataPart);
                    var actualLength = dataPartBytes.Length;
                    logEntry += $"    - 实际数据部分长度: {actualLength} 字节\n";

                    // 验证数据长度是否匹配
                    if (int.TryParse(dataLength, out int userLength))
                    {
                        logEntry += $"    - 长度匹配状态: {(userLength == actualLength ? "✅ 匹配" : "⚠️ 不匹配")}\n";
                    }
                    else
                    {
                        logEntry += $"    - 长度匹配状态: ⚠️ 数据长度格式无效\n";
                    }
                }

                logEntry += "----------------------------------------\n";

                // 在开头添加新日志
                sentEditor.Text = logEntry + sentEditor.Text;
            }
        }

        // 页面卸载时断开连接
        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            DisconnectFromServer();
        }
    }
}