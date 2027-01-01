using System;
using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Forms;

// Offline reference. Keep domains separate. Never interpret an event ID, module offset,
// parameter or number from another report as the selected incident's exception.
// https://learn.microsoft.com/windows/win32/debug/system-error-codes--0-499-
// https://learn.microsoft.com/windows/win32/seccrypto/common-hresult-values
// https://learn.microsoft.com/windows/win32/api/winerror/nf-winerror-hresult_from_win32
// https://learn.microsoft.com/openspecs/windows_protocols/ms-erref/596a1078-e883-4972-9bbc-49e60bebca55
// https://learn.microsoft.com/windows-hardware/drivers/debugger/bug-check-code-reference2
// https://learn.microsoft.com/shows/inside/e0434352
internal static class ErrorGuide {
    internal enum Domain { Auto,Win32,HResult,Exception,Stop }
    internal static readonly string[] Names={"自动匹配","Win32","HRESULT","程序异常 / NTSTATUS","蓝屏停止码"};
    internal sealed class Entry {
        internal readonly string title,boundary,next;
        internal Entry(string title,string boundary,string next){
            this.title=title;this.boundary=boundary;this.next=next;
        }
    }
    internal static string Hex(uint code){return "0x"+code.ToString("X8",CultureInfo.InvariantCulture);}
    internal static bool Parse(string text,out uint code){
        code=0;
        if(string.IsNullOrWhiteSpace(text) || text.Length>32)return false;
        string s=text.Trim();
        if(s.StartsWith("0x",StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(s,@"[a-fA-F]")){
            if(s.StartsWith("0x",StringComparison.OrdinalIgnoreCase))s=s.Substring(2);
            return Regex.IsMatch(s,@"\A[0-9A-Fa-f]{1,8}\z") && uint.TryParse(s,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out code);
        }
        if(!Regex.IsMatch(s,@"\A-?[0-9]{1,10}\z"))return false;
        if(s[0]!='-')return uint.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out code);
        int negative;
        if(!int.TryParse(s,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out negative) || negative>=0)return false;
        code=unchecked((uint)negative);return true;
    }
    internal static Domain From(ProblemFact f,out string text){
        text="";
        if(f==null)return Domain.Auto;
        string value=f.kind=="启动失败"?f.startup:f.errorCode;
        if(f.kind!="启动失败" && f.kind!="软件闪退" && f.kind!="蓝屏")return Domain.Auto;
        uint code;
        if(!Parse(value,out code) || code==0)return Domain.Auto;
        text=Hex(code);
        return f.kind=="蓝屏"?Domain.Stop:Domain.Exception;
    }
    internal static string Summary(ProblemFact f){
        string value;
        Domain domain=From(f,out value);
        uint code;
        if(domain==Domain.Auto || !Parse(value,out code))return "";
        var row=Find(domain,code);
        if(f.kind=="启动失败" && row!=null)return ""; // The startup section already explains these codes.
        return "\r\n错误码　"+value+"　"+(row==null?"离线手册暂未收录该类别的代码。":row.title+"。"+row.boundary);
    }
    // Small numbers collide across stop codes and system errors. Ask for the source.
    internal static Entry Find(Domain domain,uint code){
        switch(domain){
            case Domain.Auto:
                if(code<=65535)return null;
                return Find(Domain.HResult,code)??Find(Domain.Exception,code);
            case Domain.Win32:
                switch(code){
                    case 0:return new Entry("操作成功","该返回值没有说明其他步骤的执行情况。","查看同一操作中实际失败的步骤。");
                    case 2:return new Entry("找不到文件","可能是主文件或其依赖项。","核对报错中的文件名，并查看文件是否移动或改名。");
                    case 3:return new Entry("找不到路径","目标目录或上级路径可能不可达。","在资源管理器中逐层核对路径和盘符。");
                    case 5:return new Entry("访问被拒绝","仅凭代码无法确定涉及哪个对象或哪条策略。","记录被拒绝的操作和目标，请管理员核对现有权限。");
                    case 6:return new Entry("句柄无效","无法确认是哪个对象提前关闭。","保存工作后重新打开此程序，检查同一步骤是否仍报错。");
                    case 8:case 14:return new Entry("内存资源不足","进程限制和系统提交上限都可能影响分配。","在「性能与启动」核对当时的内存压力。");
                    case 19:return new Entry("目标介质禁止写入","设备和系统策略都可能限制写入。","先将工作副本保存到本地文档目录。");
                    case 21:return new Entry("设备尚未就绪","暂时无法访问设备，无法确认是否损坏。","检查设备连接和系统时间线，避免在传输时拔出设备。");
                    case 23:return new Entry("数据校验出错","可能发生在介质、传输或文件读取过程中。","先保留可读取的副本，再核对同期存储事件。");
                    case 32:return new Entry("文件共享冲突","另一次打开文件的方式与本次操作冲突。","保存工作，正常关闭正在使用该文件的窗口后重试。");
                    case 33:return new Entry("文件区域被锁定","文件中的目标区域正在被占用。","等待其他程序完成保存，再尝试同一操作。");
                    case 53:return new Entry("网络路径不可达","无法仅凭此码定位主机、网络或共享配置。","核对共享路径拼写和当前网络连接。");
                    case 87:return new Entry("参数无效","代码没有给出具体参数。","核对参数格式，用默认设置或简单输入复测。");
                    case 112:return new Entry("磁盘空间不足","软件写入临时目录时也可能发生。","核对目标卷和临时目录所在卷的剩余空间。");
                    case 126:return new Entry("无法找到模块","缺失的可能是某个间接依赖。","对照官方安装要求核对组件，避免单独下载不明 DLL。");
                    case 127:return new Entry("找不到所需函数","调用方与组件版本可能不匹配。","核对软件和相关组件版本是否配套。");
                    case 193:return new Entry("程序文件格式不受支持","文件格式错误、损坏或架构不兼容都可能引发此错误。","核对安装包来源和系统架构。");
                    case 206:return new Entry("文件名或路径过长","不同程序支持的路径长度可能不同。","将测试副本放在较短的本地目录下再试。");
                    case 267:return new Entry("目录名无效","无法确定是哪一段路径不符合要求。","检查工作目录是否存在，核对路径拼写。");
                }
                break;
            case Domain.HResult:
                if((code>>16)==0x8007 && (code&65535)!=0)return Find(Domain.Win32,code&65535);
                switch(code){
                    case 0:return new Entry("操作成功","这个结果只描述该次调用。","对照失败步骤的原始返回值。");
                    case 0x887a0005:return new Entry("图形设备已移除或驱动状态变化","也可能由驱动更新或重置引起。","查看应用的设备移除原因与同期显示事件。");
                    case 0x887a0006:return new Entry("图形设备执行挂起","不能单凭此码判断显卡损坏。","核对图形接口、应用版本与显示驱动恢复记录。");
                    case 0x887a0007:return new Entry("图形设备已重置","没有指明触发重置的具体任务。","对照同一场景的帧时间与驱动事件。");
                    case 0x80004001:return new Entry("所请求功能未实现","当前组件没有提供该功能。","核对软件版本与功能要求。");
                    case 0x80004002:return new Entry("不支持请求的接口","代码没有指出具体组件。","核对调用软件与扩展的版本兼容性。");
                    case 0x80004003:return new Entry("指针无效","调用过程使用了无效指针，无法确定责任模块。","记录复现步骤和软件版本，对照应用日志。");
                    case 0x80004004:return new Entry("操作已中止","无法确定是用户取消还是程序主动中止。","核对操作前的提示和程序日志。");
                    case 0x80004005:return new Entry("未指定的失败","该通用返回值没有说明根因。","查找同一时间更具体的应用错误或安装日志。");
                    case 0x8000ffff:return new Entry("调用遇到意外错误","这个返回值没有指出哪个组件出错。","对照最近变更并查阅调用方日志。");
                }
                break;
            case Domain.Exception:
                switch(code){
                    case 0xc0000006:return new Entry("页面读入失败","可能涉及本机存储或远程文件。","核对附加状态码、文件所在位置及读取异常。");
                    case 0xc0000409:return new Entry("程序触发快速失败","需要附加参数才能区分具体原因。","查看异常子码与当前应用版本的故障记录。");
                    case 0xc0000005:return new Entry("内存访问冲突","程序访问了无效或受限的地址，不能据此判定内存条损坏。","对照多次闪退的模块、版本和操作步骤。");
                    case 0xc0000017:return new Entry("内存分配失败","可用内存、提交上限和程序自身限制都可能有关。","查看故障时的提交率和进程资源趋势。");
                    case 0xc000001d:return new Entry("非法指令","无法单凭此码确定处理器是否兼容。","核对软件公布的处理器与指令集要求。");
                    case 0xc0000022:return new Entry("访问被拒绝","代码没有明确被拒绝的对象或规则。","请管理员核对目标权限和相关策略记录。");
                    case 0xc000007b:return new Entry("程序或依赖文件格式有误","位数不匹配、损坏等情况均有可能。",StartupDiagnosis.Next("0xc000007b"));
                    case 0xc0000094:return new Entry("整数除零异常","没有给出触发该运算的输入。","保留原文件，使用空白文档或默认输入复测。");
                    case 0xc00000fd:return new Entry("线程栈空间耗尽","无法据此推断整机内存不足。","比较简单任务和原任务，记录引发异常的操作。");
                    case 0xc0000135:return new Entry("找不到所需 DLL","此码没有指出具体缺少的文件。",StartupDiagnosis.Next("0xc0000135"));
                    case 0xc0000138:case 0xc0000139:return new Entry("找不到组件中的函数入口","调用方和依赖版本可能不一致。",StartupDiagnosis.Next("0xc0000139"));
                    case 0xc0000142:return new Entry("DLL 初始化失败","不能仅凭此码找出初始化失败的组件。",StartupDiagnosis.Next("0xc0000142"));
                    case 0xc0000374:return new Entry("检测到堆损坏","报告异常的位置可能晚于引发损坏的操作。","对照重复闪退时的版本、模块和最近变更。");
                    case 0xe0434352:return new Entry(".NET 程序异常","代码只说明异常类型所属的运行环境。","查阅同时刻的 .NET Runtime 记录，核对具体异常类型。");
                }
                break;
            case Domain.Stop:
                const string dump="结合停止参数与转储调用栈核对，单个停止码不能确定责任驱动。";
                switch(code){
                    case 0x0a:return new Entry("高优先级下内存访问异常",dump,"查看问题前后的驱动变更和转储记录。");
                    case 0x1a:return new Entry("内存管理遇到严重错误","软件、驱动和硬件都可能影响内存管理。","核对停止参数及同一时间的硬件错误记录。");
                    case 0x24:return new Entry("NTFS 文件系统异常","存储链路、驱动和文件系统都可能涉及。","保留重要文件副本，核对存储超时或断连记录。");
                    case 0x3b:return new Entry("系统服务调用发生异常",dump,"对照停止参数中的异常码及最近的驱动变更。");
                    case 0x50:return new Entry("访问了无效的系统内存",dump,"查看是否反复出现相同停止参数或模块。");
                    case 0x7b:return new Entry("无法访问启动设备","启动阶段无法正常访问系统卷，原因尚不明确。","核对最近的存储设备和驱动变更，保留当前启动配置。");
                    case 0x9f:return new Entry("驱动电源状态异常",dump,"查看睡眠、唤醒和设备事件是否在相同时间出现。");
                    case 0xd1:return new Entry("驱动在高优先级下异常访问内存",dump,"查看同一时间的驱动变更和转储。");
                    case 0xef:return new Entry("关键系统进程终止","无法仅凭停止码确定是哪个进程或终止原因。","核对转储、应用错误和存储事件的先后顺序。");
                    case 0x116:return new Entry("显卡超时后恢复失败","显示驱动、硬件或其他系统负载都可能有关。","对照显示驱动版本及此前是否有超时恢复事件。");
                    case 0x124:return new Entry("系统报告不可纠正的硬件错误","停止码本身没有指出哪个部件损坏。","核对同一时间的 WHEA 记录及对应设备。");
                    case 0x101:return new Entry("处理器时钟中断超时",dump,"对照处理器负载、固件变更及硬件错误报告。");
                    case 0x119:return new Entry("图形调度出现严重错误",dump,"查看显示驱动版本与显卡恢复事件。");
                    case 0x133:return new Entry("延迟调用或中断处理耗时异常",dump,"检查同期 DPC 和中断占用，核对转储中的调用栈。");
                }
                break;
        }
        return null;
    }
}

internal sealed partial class Dashboard {
    internal Form ErrorWindow(ProblemFact target){
        var bodyFont=UiTheme.Type(14);
        var dialog=new Form{Name="errorGuide",Text="错误码解释 · WhereError",Font=bodyFont,Icon=Icon,
            StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),
            MinimumSize=new Size(680,525),ClientSize=new Size(752,492),Padding=new Padding(24),
            ForeColor=Theme.TextPrimary,BackColor=Theme.CanvasBg};
        var heading=UiTheme.Type(21,true);
        var small=UiTheme.Type(13,true);
        var number=UiTheme.Type(16,true,true);
        dialog.Disposed+=(o,e)=>{bodyFont.Dispose();heading.Dispose();small.Dispose();number.Dispose();};
        var label=new Func<string,Color,Font,Label>((caption,ink,face)=>new Label{Text=caption,ForeColor=ink,
            Font=face,Dock=DockStyle.Fill,UseMnemonic=false,Margin=Padding.Empty,TextAlign=ContentAlignment.MiddleLeft});
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=6,Margin=Padding.Empty};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(int n in new[]{34,32,48,52})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,n));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        layout.Controls.Add(label("错误码解释",Theme.TextPrimary,heading),0,0);
        layout.Controls.Add(label("选择代码来源，输入十进制或以 0x 开头的十六进制。事件 ID 请在原报告中查看。",Theme.TextMuted,bodyFont),0,1);
        var fields=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0,8,0,0)};
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,203));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var source=Choice(ErrorGuide.Names);source.Name="codeDomain";source.AccessibleName="代码来源";
        source.Dock=DockStyle.Top;source.Margin=new Padding(0,4,10,0);source.FlatStyle=FlatStyle.Flat;
        source.BackColor=Theme.Surface;source.ForeColor=Theme.TextPrimary;
        var input=new TextBox{Name="codeValue",AccessibleName="错误码",Dock=DockStyle.Top,BackColor=Theme.Surface,
            ForeColor=Theme.TextPrimary,BorderStyle=BorderStyle.FixedSingle,Font=number,MaxLength=32,Margin=new Padding(0,4,10,0)};
        fields.Controls.Add(source,0,0);fields.Controls.Add(input,1,0);
        layout.Controls.Add(fields,0,2);
        var examples=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=new Padding(0,3,0,8)};
        examples.Controls.Add(new Label{Text="常见代码",ForeColor=Theme.TextMuted,AutoSize=true,Margin=new Padding(0,8,14,0)});
        foreach(var item in new[]{Tuple.Create("Win32  5",1,"5"),Tuple.Create("0x80070005",2,"0x80070005"),
            Tuple.Create("0xC000007B",3,"0xC000007B"),Tuple.Create("蓝屏  0x116",4,"0x116")}){
            examples.Controls.Add(Command(item.Item1,()=>{source.SelectedIndex=item.Item2;input.Text=item.Item3;}));
        }
        layout.Controls.Add(examples,0,3);
        var body=new RoundedPanel{Dock=DockStyle.Fill,BackColor=Theme.Surface,Edge=Theme.Border,
            Margin=new Padding(0,0,0,6),Padding=new Padding(20,12,20,12)};
        var guide=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=4};
        guide.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,96));guide.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        guide.RowStyles.Add(new RowStyle(SizeType.Absolute,32));guide.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        guide.RowStyles.Add(new RowStyle(SizeType.Percent,50));guide.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        var code=label("",Theme.AccentTeal,small);code.Name="codeLabel";
        var title=label("",Theme.TextPrimary,heading);title.Name="codeTitle";
        var facts=label("",Theme.TextSecondary,bodyFont);facts.Name="codeLimits";
        var advice=label("",Theme.TextPrimary,bodyFont);advice.Name="codeAction";
        guide.Controls.Add(code,0,0);guide.SetColumnSpan(code,2);
        guide.Controls.Add(title,0,1);guide.SetColumnSpan(title,2);
        guide.Controls.Add(label("如何理解",Theme.TextMuted,small),0,2);guide.Controls.Add(facts,1,2);
        guide.Controls.Add(label("先试一步",Theme.AccentTeal,small),0,3);guide.Controls.Add(advice,1,3);
        body.Controls.Add(guide);layout.Controls.Add(body,0,4);
        string initial;
        var family=ErrorGuide.From(target,out initial);
        Action render=()=>{
            uint n;
            var kind=(ErrorGuide.Domain)source.SelectedIndex;
            code.Text="离线手册";
            if(!ErrorGuide.Parse(input.Text,out n)){
                bool empty=string.IsNullOrWhiteSpace(input.Text);
                title.Text=empty?"输入错误码，或选择上方示例":"请检查错误码格式";
                facts.Text=empty?(target==null?"不同类别的同一个数字可能有不同含义。":"此问题未提取到明确的错误码。"):"仅支持一个 32 位数值。带符号的十进制负数会按 32 位转换。";
                advice.Text="从提示框或原文中复制单个代码，例如 0xC000007B。";
                return;
            }
            var row=ErrorGuide.Find(kind,n);
            var matched=kind;
            if(row!=null && kind==ErrorGuide.Domain.Auto)matched=ErrorGuide.Find(ErrorGuide.Domain.HResult,n)!=null?
                ErrorGuide.Domain.HResult:ErrorGuide.Domain.Exception;
            code.Text=ErrorGuide.Hex(n)+"   /   "+ErrorGuide.Names[(int)matched]+
                (kind==ErrorGuide.Domain.Auto && row!=null?"（候选）":"")+
                (matched==ErrorGuide.Domain.HResult && n>>16==0x8007 && n!=0x80070000?"   ·   Win32 "+(n&65535):"");
            if(kind==ErrorGuide.Domain.Auto && n<=65535){
                title.Text="请选择代码来源";facts.Text="系统错误和蓝屏停止码可能使用相同数字。";
                advice.Text="先确认提示来自 Windows 系统错误还是蓝屏，再从左上方下拉框选择。";return;
            }
            if(row==null){
                title.Text="离线手册暂未收录";facts.Text="仅凭这串数字无法可靠判断原因。";
                advice.Text="核对原文中的来源和进制，保留完整提示与发生时间。";return;
            }
            title.Text=row.title;facts.Text=row.boundary;advice.Text=row.next;
        };
        var reset=Command(initial==""?"清空":"本次代码",()=>{source.SelectedIndex=(int)family;input.Text=initial;input.Focus();input.SelectAll();});
        fields.Controls.Add(reset,2,0);
        source.SelectedIndexChanged+=(s,e)=>render();input.TextChanged+=(s,e)=>render();
        source.SelectedIndex=(int)family;input.Text=initial;render();
        var footer=new Panel{Dock=DockStyle.Fill,Margin=new Padding(0,6,0,0)};
        var close=Command("关闭",()=>dialog.Close(),true);close.Dock=DockStyle.Right;
        footer.Controls.Add(label("本机查询，不上传输入内容，也不会自动更改设置。",Theme.TextMuted,bodyFont));
        var book=Command("离线手册",()=>{using(var manual=Handbook(target))manual.ShowDialog(dialog);});book.Dock=DockStyle.Right;
        footer.Controls.Add(book);footer.Controls.Add(close);layout.Controls.Add(footer,0,5);
        dialog.CancelButton=close;dialog.Controls.Add(layout);
        dialog.Shown+=(s,e)=>{input.Focus();input.SelectAll();};
        return dialog;
    }
}
