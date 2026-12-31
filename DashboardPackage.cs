using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class Dashboard {
    internal Form IssueWindow(Dictionary<string,byte[]> files,bool imported){
        string body=IssuePackage.Read(files[IssuePackage.FileName]).Render();
        var dialog=new Form{Text=imported?"离线问题包 · 只读":"预览匿名问题包",Name="issueWindow",Font=Font,Icon=Icon,
            AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,StartPosition=FormStartPosition.CenterParent,
            MinimumSize=new Size(540,380),Size=new Size(820,580),Padding=new Padding(20),BackColor=Theme.Surface,ForeColor=Theme.TextPrimary};
        var box=OutputBox();box.Name="issueText";box.ForeColor=Theme.TextPrimary;box.BackColor=Theme.Surface;
        box.Text=body;box.Select(0,0);
        var notice=new Label{Dock=DockStyle.Top,AutoSize=false,Height=54,ForeColor=Theme.TextMuted,
            Text=imported?"外部资料 · 只读查看，不会添加到本机历史。内容来自分享者，未经本机验证。":
            "请核对下方全部内容。ZIP 只含当前问题的匿名数据，不含名称、路径、原始日志或转储。保存后由你决定是否发送。"};
        var bar=Toolbar();bar.Dock=DockStyle.Bottom;bar.Padding=new Padding(0,12,0,0);
        if(!imported){
            var save=Command("保存匿名 ZIP…",()=>{
                using(var picker=new SaveFileDialog{FileName="WhereError-Issue.zip",DefaultExt="zip",Filter="匿名问题包 (*.zip)|*.zip",OverwritePrompt=true}){
                    if(picker.ShowDialog(dialog)!=DialogResult.OK)return;
                    FaultPackage.Save(picker.FileName,files);
                    dialog.DialogResult=DialogResult.OK;
                }
            },true);
            save.Name="saveIssue";bar.Controls.Add(save);
        }
        bar.Controls.Add(Command(imported?"关闭":"返回",()=>dialog.Close()));
        dialog.Controls.Add(box);dialog.Controls.Add(notice);dialog.Controls.Add(bar);
        return dialog;
    }
}
