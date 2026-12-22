using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace MEP_Coor_Element_ver1.UpDownTool
{
    public partial class ToolDialog : Window
    {
        public ToolDialog()
        {
            InitializeComponent();
            MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 40);
            messageScroll.MaxHeight = Math.Max(90, Math.Min(340, MaxHeight - 280));
        }
        public void Configure(string title, string message, NoticeTone tone, bool confirm = false, string note = null)
        {
            heading.Text=title;
            messageText.Text=message;
            toneLabel.Text=confirm ? "MODEL PREVIEW" : tone.ToString().ToUpperInvariant();
            badgeIcon.Text=tone == NoticeTone.Error ? "×" : tone == NoticeTone.Warning ? "!" : tone == NoticeTone.Success ? "✓" : "i";
            badge.Background=(Brush)new BrushConverter().ConvertFromString(tone == NoticeTone.Error ? "#F3E4DF" : tone == NoticeTone.Warning ? "#F1E8D5" : "#E8E2DA");
            badgeIcon.Foreground=(Brush)new BrushConverter().ConvertFromString(tone == NoticeTone.Error ? "#914D3F" : "#6F6044");
            cancelButton.Visibility=confirm ? Visibility.Visible : Visibility.Collapsed;
            cancelButton.IsDefault=confirm;
            acceptButton.IsDefault=!confirm;
            acceptButton.Content=confirm ? "Apply result" : "Close";
            footnote.Text=note ?? "Review the details, then close this message to return to settings.";
        }
        public static bool Present(IntPtr owner, string title, string message, NoticeTone tone, bool confirm = false, string note = null)
        {
            var dialog=new ToolDialog();
            if (owner != IntPtr.Zero) new WindowInteropHelper(dialog).Owner=owner;
            dialog.Configure(title,message,tone,confirm,note);
            return dialog.ShowDialog() == true;
        }
        private void Accept_Click(object sender, RoutedEventArgs e) { DialogResult=true; }
        private void Close_Click(object sender, RoutedEventArgs e) { DialogResult=false; }
        private void Dialog_KeyDown(object sender, KeyEventArgs e)
        { if (e.Key == Key.Escape) { e.Handled=true; DialogResult=false; } }
        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(heading.Text + Environment.NewLine + messageText.Text); footnote.Text="Details copied to clipboard."; }
            catch (System.Runtime.InteropServices.ExternalException) { footnote.Text="Clipboard is busy. Select the message text and press Ctrl+C."; }
        }
    }
}
