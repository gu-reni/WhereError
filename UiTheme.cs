using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class UiTheme {
    internal static readonly UiTheme LightMode=new UiTheme(false), DarkMode=new UiTheme(true);
    internal readonly bool Dark;
    private UiTheme(bool dark){Dark=dark;}
    static Color Hex(int rgb){return Color.FromArgb(unchecked((int)0xff000000)|rgb);}
    // Native controls require opaque colors, unlike GDI+ brushes.
    internal static Color Over(Color ink,Color background){
        int a=ink.A,b=255-a;
        return Color.FromArgb((ink.R*a+background.R*b)/255,(ink.G*a+background.G*b)/255,(ink.B*a+background.B*b)/255);
    }
    // Framework apps without the WinForms DPI opt-in can report DeviceDpi=96
    // even after AutoScaleMode.Dpi has scaled the form to the system DPI.
    internal static float Scale(Control c){
        var form=c.FindForm();
        return (c.DeviceDpi==96 && form!=null && form.AutoScaleMode==AutoScaleMode.Dpi
            ?form.CurrentAutoScaleDimensions.Width:c.DeviceDpi)/96f;
    }
    internal static int Px(Control c,int logical){return (int)Math.Round(logical*Scale(c));}
    internal static Font Type(float pixels,bool bold=false,bool numeric=false){
        var style=bold?FontStyle.Bold:FontStyle.Regular;
        var font=new Font(numeric?"Segoe UI":"Microsoft YaHei UI",pixels*.75f,style);
        if(numeric || font.Name=="Microsoft YaHei UI")return font;
        font.Dispose();
        return new Font("Segoe UI",pixels*.75f,style);
    }
    internal readonly Color BrandInk=Hex(0x0F2134);
    internal readonly Color SidebarSub=Hex(0x7C93AD),Badge=Hex(0xF59E0B),BadgeInk=Hex(0x111827);
    internal readonly Color Online=Hex(0x4ADE80),OnPrimary=Color.White;
    internal Color SidebarBg { get { return Dark ? Hex(0x0B1624) : Hex(0x112236); } }
    internal Color SidebarHover { get { return Color.FromArgb(15,255,255,255); } }
    internal Color SidebarActive { get { return Color.FromArgb(36,169,227,75); } }
    internal Color SidebarText { get { return Dark ? Hex(0x8FA3BA) : Hex(0xA3B5CA); } }
    internal Color SidebarTextActive { get { return Hex(0xFFFFFF); } }
    internal Color BrandLime { get { return Hex(0xA9E34B); } }
    internal Color CanvasBg { get { return Dark ? Hex(0x0F1B2B) : Hex(0xF3F6FA); } }
    internal Color Surface { get { return Dark ? Hex(0x152336) : Hex(0xFFFFFF); } }
    internal Color SurfaceSub { get { return Dark ? Hex(0x122032) : Hex(0xF8FAFC); } }
    internal Color SurfaceHover { get { return Dark ? Hex(0x1B2C43) : Hex(0xF1F5F9); } }
    internal Color Border { get { return Dark ? Color.FromArgb(36,148,163,184) : Hex(0xE4EAF1); } }
    internal Color BorderStrong { get { return Dark ? Color.FromArgb(61,148,163,184) : Hex(0xCDD7E3); } }
    internal Color TextPrimary { get { return Dark ? Hex(0xF1F5F9) : Hex(0x0F172A); } }
    internal Color TextSecondary { get { return Dark ? Hex(0xCBD5E1) : Hex(0x334155); } }
    internal Color TextMuted { get { return Dark ? Hex(0x8FA3BA) : Hex(0x64748B); } }
    internal Color TextMuted2 { get { return Dark ? Hex(0x64748B) : Hex(0x94A3B8); } }
    internal Color AccentTeal { get { return Dark ? Hex(0x14B8A6) : Hex(0x00766F); } }
    internal Color AccentTealHover { get { return Dark ? Hex(0x0D9488) : Hex(0x005F59); } }
    internal Color AccentTealSoft { get { return Dark ? Color.FromArgb(36,20,184,166) : Hex(0xE6F4F2); } }
    internal Color AccentTealBorder { get { return Dark ? Color.FromArgb(87,20,184,166) : Hex(0xB3DCD7); } }
    internal Color AccentBlue { get { return Dark ? Hex(0x38BDF8) : Hex(0x0284C7); } }
    internal Color Ok { get { return Dark ? Hex(0x4ADE80) : Hex(0x15803D); } }
    internal Color OkBg { get { return Dark ? Color.FromArgb(36,34,197,94) : Hex(0xDCFCE7); } }
    internal Color Warn { get { return Dark ? Hex(0xFBBF24) : Hex(0xB45309); } }
    internal Color WarnBg { get { return Dark ? Color.FromArgb(41,245,158,11) : Hex(0xFEF3C7); } }
    internal Color WarnSurface { get { return Dark ? Color.FromArgb(18,245,158,11) : Hex(0xFFFCF0); } }
    internal Color WarnBorder { get { return Dark ? Color.FromArgb(71,245,158,11) : Hex(0xF8DF8B); } }
    internal Color Danger { get { return Dark ? Hex(0xF87171) : Hex(0xB91C1C); } }
    internal Color DangerBg { get { return Dark ? Color.FromArgb(41,239,68,68) : Hex(0xFEE2E2); } }
    internal Color DangerBorder { get { return Dark ? Color.FromArgb(76,239,68,68) : Hex(0xFECACA); } }
    internal Color Info { get { return Dark ? Hex(0x60A5FA) : Hex(0x1D4ED8); } }
    internal Color InfoBg { get { return Dark ? Color.FromArgb(41,59,130,246) : Hex(0xDBEAFE); } }
    internal Color InfoSurface { get { return Dark ? Color.FromArgb(20,59,130,246) : Hex(0xF2F7FF); } }
    internal Color InfoBorder { get { return Dark ? Color.FromArgb(66,59,130,246) : Hex(0xC5DCFF); } }
}
