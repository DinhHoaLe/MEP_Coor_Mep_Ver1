using Autodesk.Revit.UI;
using MEP_Coor_Element_ver1.UpDownTool.DuctCutEvent;
using MEP_Coor_Element_ver1.UpDownTool;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using System.Windows.Media;

namespace MEP_Coor_Element_ver1.UpDownTool
{
    public partial class UpAndDown : Window
    {
        private readonly MEPDuctCutEvent handler;
        private readonly ExternalEvent externalEvent;
        private bool ready, busy;
        public bool IsClosed { get; private set; }
        private const string Kind = "Auto";
        private static string SettingsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MEP Clash Avoidance");
        private static string SettingsPath => Path.Combine(SettingsFolder, "settings.xml");
        private static string PresetsPath => Path.Combine(SettingsFolder, "presets.xml");
        private XElement presets = new XElement("Presets");
        public UpAndDown()
        {
            InitializeComponent();
            cbbOption.ItemsSource = new[] { "Cut Up", "Cut Down", "Cut Left", "Cut Right" };
            cbbAngle.ItemsSource = new[] { "45°", "90°", "30°", "60°", "Custom" };
            cbbMode.ItemsSource = new[] { "Once · return to settings", "Continuous · repeat until Esc" };
            cbbElevation.ItemsSource = new[] { "Relative offset · Up / Down", "Target centerline Z · internal origin" };
            cbbOption.SelectedIndex = 1;
            cbbAngle.SelectedIndex = cbbMode.SelectedIndex = cbbElevation.SelectedIndex = 0;
            SetElbowChoices(new List<ElbowChoice>(), "Click Advanced to read elbow types from the active model.");
            LoadSettings();
            handler = new MEPDuctCutEvent { window = this };
            externalEvent = ExternalEvent.Create(handler);
            ready = true;
            UpdatePreview();
        }
        private void SelectionChanged(object sender, SelectionChangedEventArgs e) { if (ready) UpdatePreview(); }
        private void OffsetChanged(object sender, TextChangedEventArgs e) { if (ready) UpdatePreview(); }
        private static bool Number(string text, out double value) => double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
        private bool TryGetAngle(out double angle)
        {
            angle = cbbAngle.SelectedIndex == 0 ? 45 : cbbAngle.SelectedIndex == 1 ? 90 :
                cbbAngle.SelectedIndex == 2 ? 30 : cbbAngle.SelectedIndex == 3 ? 60 : 45;
            if (cbbAngle.SelectedIndex == 4 && !Number(tbCustomAngle.Text, out angle)) return false;
            return angle > 0 && angle <= 90;
        }
        private void UpdatePreview()
        {
            string option = cbbOption.SelectedItem.ToString();
            bool move = option.StartsWith("Move"), target = cbbElevation.SelectedIndex == 1;
            double angle;
            bool validAngle = TryGetAngle(out angle);
            customAnglePanel.Visibility = !move && cbbAngle.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
            targetPanel.Visibility = target ? Visibility.Visible : Visibility.Collapsed;
            cbbAngle.IsEnabled = !move;
            tbCustomAngle.IsEnabled = !move && cbbAngle.SelectedIndex == 4;
            batchCut.IsEnabled = false;
            tbClearance.IsEnabled = !move;
            useSelection.IsEnabled = autoFittings.IsEnabled = move;
            tbOffset.IsEnabled = !target;
            elbowPanel.IsEnabled = !move;
            elbowPipe.IsEnabled = enablePipe.IsChecked == true;
            elbowConduit.IsEnabled = enableConduit.IsChecked == true;
            elbowTray.IsEnabled = enableTray.IsChecked == true;
            elbowDuct.IsEnabled = enableDuct.IsChecked == true;
            previewTitle.Text = Kind + " · " + (target ? (move ? "Move to Z" : "Cut to Z") : option)
                + (move ? "" : " · " + (validAngle ? angle.ToString("0.###", CultureInfo.CurrentCulture) + "°" : "Invalid angle"));
            previewLegend.Text = "Dashed = original · Color = result · Schematic only";
            btnOk.Content = cbbMode.SelectedIndex == 1 ? "Start continuous" : "Apply once";
            hint.Text = "Pick a straight Pipe/Duct, then choose Up/Down for Z or Left/Right for a side offset on XY. Select one or more primary obstacles.";
            // The elevation direction is unknown until a model reference is picked.
            img.Source = MEPSymbols.Create(Kind, option, validAngle ? angle : 45, target ? "Target Z " + tbTarget.Text : tbOffset.Text);
        }
        private bool Validate(out double offset, out double angle, out double target, out double clearance)
        {
            offset = 1000; angle = 45; target = 0; clearance = 25;
            if (EnabledKinds().Length == 0) { SetStatus("Select at least one category in Model & Routing.", NoticeTone.Warning); return false; }
            bool move = cbbOption.SelectedItem.ToString().StartsWith("Move"), targetMode = cbbElevation.SelectedIndex == 1;
            if (!targetMode && (!Number(tbOffset.Text, out offset) || offset <= 0))
            { SetStatus("Enter a finite positive offset in mm.", NoticeTone.Warning); tbOffset.Focus(); return false; }
            if (!move && !TryGetAngle(out angle))
            { SetStatus("Angle must be greater than 0 and up to 90 degrees.", NoticeTone.Warning); tbCustomAngle.Focus(); return false; }
            if (targetMode && !Number(tbTarget.Text, out target))
            { SetStatus("Enter a finite target Z in mm from Revit internal origin.", NoticeTone.Warning); tbTarget.Focus(); return false; }
            if (!move && (!Number(tbClearance.Text, out clearance) || clearance < 0))
            { SetStatus("Minimum straight length must be a finite nonnegative value in mm.", NoticeTone.Warning); tbClearance.Focus(); return false; }
            return true;
        }
        private void btnOk_Click(object sender, RoutedEventArgs e)
        {
            double offset, angle, target, clearance;
            if (busy || !Validate(out offset, out angle, out target, out clearance)) return;
            handler.Request = new MEPRequest(Kind, cbbOption.SelectedItem.ToString(), angle, offset, cbbMode.SelectedIndex == 1, useSelection.IsChecked == true, modelPreview.IsChecked == true);
            SaveSettings();
            if (externalEvent.Raise() != ExternalEventRequest.Accepted)
            { handler.Request = null; SetStatus("Revit is busy. Try again.", NoticeTone.Warning); return; }
            busy = true;
            btnOk.IsEnabled = btnCancel.IsEnabled = configurationPanel.IsEnabled = false;
            SetStatus("Click a Pipe/Duct, then choose an offset direction and select the primary obstacle(s)…");
        }
        public void SetStatus(string text, NoticeTone tone = NoticeTone.Info)
        {
            status.Text=text;
            statusIcon.Text=tone == NoticeTone.Error ? "×" : tone == NoticeTone.Warning ? "!" : tone == NoticeTone.Success ? "✓" : "i";
            statusCard.Background=(Brush)new BrushConverter().ConvertFromString(tone == NoticeTone.Error ? "#F3E4DF" : tone == NoticeTone.Warning ? "#F1E8D5" : tone == NoticeTone.Success ? "#E5EADC" : "#E8E2DA");
            statusIcon.Foreground=(Brush)new BrushConverter().ConvertFromString(tone == NoticeTone.Error ? "#914D3F" : "#6F6044");
        }
        public void CompleteRequest()
        {
            busy = false;
            btnOk.IsEnabled = btnCancel.IsEnabled = configurationPanel.IsEnabled = true;
            UpdatePreview();
            if (IsClosed) externalEvent.Dispose();
        }
        private XElement CaptureSettings()
        {
            return new XElement("Settings", new XElement("Operation", cbbOption.SelectedIndex), new XElement("Angle", cbbAngle.SelectedIndex),
                new XElement("CustomAngle", Invariant(tbCustomAngle.Text, 30)), new XElement("Mode", cbbMode.SelectedIndex),
                new XElement("Offset", Invariant(tbOffset.Text, 1000)), new XElement("UseSelection", useSelection.IsChecked == true),
                new XElement("Preview", modelPreview.IsChecked == true), new XElement("AutoFittings", autoFittings.IsChecked == true),
                new XElement("BatchCut", batchCut.IsChecked == true), new XElement("Elevation", cbbElevation.SelectedIndex),
                new XElement("Target", Invariant(tbTarget.Text, 0)), new XElement("Clearance", Invariant(tbClearance.Text, 25)),
                new XElement("EnablePipe",enablePipe.IsChecked == true), new XElement("EnableConduit",enableConduit.IsChecked == true),
                new XElement("EnableTray",enableTray.IsChecked == true), new XElement("EnableDuct",enableDuct.IsChecked == true),
                ElbowSetting("Pipe",elbowPipe), ElbowSetting("Conduit",elbowConduit), ElbowSetting("Tray",elbowTray), ElbowSetting("Duct",elbowDuct));
        }
        private void CategoryChanged(object sender, RoutedEventArgs e) { if (ready) UpdatePreview(); }
        private string[] EnabledKinds()
        {
            var kinds = new List<string>();
            if (enablePipe.IsChecked == true) kinds.Add("Pipe");
            if (enableConduit.IsChecked == true) kinds.Add("Conduit");
            if (enableTray.IsChecked == true) kinds.Add("Cable Tray");
            if (enableDuct.IsChecked == true) kinds.Add("Duct");
            return kinds.ToArray();
        }
        private Dictionary<string,string> SelectedElbows() => new Dictionary<string,string> {
            { "Pipe",(string)elbowPipe.SelectedValue ?? "" }, { "Conduit",(string)elbowConduit.SelectedValue ?? "" },
            { "Cable Tray",(string)elbowTray.SelectedValue ?? "" }, { "Duct",(string)elbowDuct.SelectedValue ?? "" } };
        private static XElement ElbowSetting(string key, ComboBox box)
        { return new XElement("Elbow" + key, new XAttribute("Key",(string)box.SelectedValue ?? ""), new XAttribute("Label",(box.SelectedItem as ElbowChoice)?.Label ?? "Auto · existing routing")); }
        private static void LoadElbowSetting(XElement root, string key, ComboBox box)
        {
            var saved=root.Element("Elbow" + key);
            if (saved == null) return;
            string value=(string)saved.Attribute("Key") ?? "";
            var options=(box.ItemsSource as IEnumerable<ElbowChoice> ?? new List<ElbowChoice>()).ToList();
            if (!options.Any(c=>c.Key == value)) options.Add(new ElbowChoice { Key=value, Label="[Refresh / missing] " + ((string)saved.Attribute("Label") ?? key) });
            box.ItemsSource=options; box.SelectedValue=value;
        }
        private static void BindElbows(ComboBox box, string kind, IList<ElbowChoice> choices)
        {
            string key=(string)box.SelectedValue ?? "";
            string label=(box.SelectedItem as ElbowChoice)?.Label ?? key;
            var options=new List<ElbowChoice> { new ElbowChoice { Kind=kind,Key="",Label="Auto · existing routing" } };
            options.AddRange(choices.Where(c=>c.Kind == kind));
            if (!options.Any(c=>c.Key == key)) options.Add(new ElbowChoice { Kind=kind,Key=key,Label="[Missing in model] " + label });
            box.ItemsSource=options; box.SelectedValue=key;
        }
        public void SetElbowChoices(IList<ElbowChoice> choices, string source)
        {
            BindElbows(elbowPipe,"Pipe",choices); BindElbows(elbowConduit,"Conduit",choices);
            BindElbows(elbowTray,"Cable Tray",choices); BindElbows(elbowDuct,"Duct",choices);
            catalogStatus.Text=source + " · " + choices.Count + " loaded elbow types. Refresh after changing model or loading families.";
        }
        private void RefreshElbows_Click(object sender, RoutedEventArgs e)
        {
            if (busy) return;
            handler.RefreshCatalog=true;
            if (externalEvent.Raise() != ExternalEventRequest.Accepted)
            { handler.RefreshCatalog=false; SetStatus("Revit is busy. Try again.", NoticeTone.Warning); return; }
            busy=true; btnOk.IsEnabled=btnCancel.IsEnabled=configurationPanel.IsEnabled=false;
            SetStatus("Reading elbow types from active model…");
        }
        private static string Invariant(string text, double fallback)
        { double value; return (Number(text, out value) ? value : fallback).ToString(CultureInfo.InvariantCulture); }
        private static void Index(XElement root, string key, ComboBox box, int count)
        { int value; if (int.TryParse((string)root.Element(key), out value) && value >= 0 && value < count) box.SelectedIndex = value; }
        private static void Numeric(XElement root, string key, TextBox box, double minimum, double maximum)
        {
            double value;
            if (double.TryParse((string)root.Element(key), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value) && value >= minimum && value <= maximum)
                box.Text = value.ToString(CultureInfo.CurrentCulture);
        }
        private static void Flag(XElement root, string key, CheckBox box)
        { bool value; if (bool.TryParse((string)root.Element(key), out value)) box.IsChecked = value; }
        private void ApplySettings(XElement root)
        {
            if (root == null) return;
            bool previous = ready; ready = false;
            try
            {
                Index(root,"Operation",cbbOption,4); Index(root,"Angle",cbbAngle,5); Index(root,"Mode",cbbMode,2); Index(root,"Elevation",cbbElevation,2);
                Numeric(root,"Offset",tbOffset,double.Epsilon,double.MaxValue); Numeric(root,"CustomAngle",tbCustomAngle,double.Epsilon,90);
                Numeric(root,"Target",tbTarget,-double.MaxValue,double.MaxValue); Numeric(root,"Clearance",tbClearance,0,double.MaxValue);
                Flag(root,"EnablePipe",enablePipe); Flag(root,"EnableConduit",enableConduit); Flag(root,"EnableTray",enableTray); Flag(root,"EnableDuct",enableDuct);
                LoadElbowSetting(root,"Pipe",elbowPipe); LoadElbowSetting(root,"Conduit",elbowConduit); LoadElbowSetting(root,"Tray",elbowTray); LoadElbowSetting(root,"Duct",elbowDuct);
                Flag(root,"UseSelection",useSelection); Flag(root,"Preview",modelPreview); Flag(root,"AutoFittings",autoFittings); Flag(root,"BatchCut",batchCut);
            }
            finally { ready = previous; }
            if (ready) UpdatePreview();
        }
        private static bool StorageError(Exception ex) => ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException;
        private void LoadSettings()
        {
            try { if (File.Exists(SettingsPath)) ApplySettings(XElement.Load(SettingsPath)); }
            catch (Exception ex) when (StorageError(ex)) { SetStatus("Could not load settings; using defaults.", NoticeTone.Warning); }
            try { if (File.Exists(PresetsPath)) presets = XElement.Load(PresetsPath); RefreshPresets(); }
            catch (Exception ex) when (StorageError(ex)) { SetStatus("Could not read presets. Check the preset file before saving.", NoticeTone.Warning); }
        }
        private void SaveSettings()
        {
            try
            {
                if (rememberSettings.IsChecked != true) { if (File.Exists(SettingsPath)) File.Delete(SettingsPath); return; }
                Directory.CreateDirectory(SettingsFolder);
                CaptureSettings().Save(SettingsPath);
            }
            catch (Exception ex) when (StorageError(ex)) { SetStatus("Could not save settings. Session remains usable.", NoticeTone.Warning); }
        }
        private void RefreshPresets() { cbbPreset.ItemsSource = presets.Elements("Preset").Select(p => (string)p.Attribute("Name")).OrderBy(n=>n).ToList(); }
        private void SavePreset_Click(object sender, RoutedEventArgs e)
        {
            double offset, angle, target, clearance;
            string name = cbbPreset.Text.Trim();
            if (name.Length == 0 || name.Length > 80) { SetStatus("Enter a preset name (1–80 characters).", NoticeTone.Warning); return; }
            if (!Validate(out offset,out angle,out target,out clearance)) return;
            var next = new XElement(presets);
            var existing = next.Elements("Preset").FirstOrDefault(p=>string.Equals((string)p.Attribute("Name"),name,StringComparison.OrdinalIgnoreCase));
            existing?.Remove();
            next.Add(new XElement("Preset",new XAttribute("Name",name),CaptureSettings()));
            if (WritePresets(next)) { cbbPreset.Text = name; SetStatus("Preset saved: " + name, NoticeTone.Success); }
        }
        private void LoadPreset_Click(object sender, RoutedEventArgs e)
        {
            var preset = presets.Elements("Preset").FirstOrDefault(p=>string.Equals((string)p.Attribute("Name"),cbbPreset.Text.Trim(),StringComparison.OrdinalIgnoreCase));
            if (preset == null) { SetStatus("Choose an existing preset.", NoticeTone.Warning); return; }
            ApplySettings(preset.Element("Settings")); SetStatus("Preset loaded: " + (string)preset.Attribute("Name"), NoticeTone.Success);
        }
        private void DeletePreset_Click(object sender, RoutedEventArgs e)
        {
            var next = new XElement(presets);
            var preset = next.Elements("Preset").FirstOrDefault(p=>string.Equals((string)p.Attribute("Name"),cbbPreset.Text.Trim(),StringComparison.OrdinalIgnoreCase));
            if (preset == null) { SetStatus("Choose an existing preset.", NoticeTone.Warning); return; }
            preset.Remove(); if (WritePresets(next)) { cbbPreset.Text = ""; SetStatus("Preset deleted.", NoticeTone.Success); }
        }
        private bool WritePresets(XElement next)
        {
            try { Directory.CreateDirectory(SettingsFolder); next.Save(PresetsPath); presets=next; RefreshPresets(); return true; }
            catch (Exception ex) when (StorageError(ex)) { SetStatus("Could not save presets: " + ex.Message, NoticeTone.Warning); return false; }
        }
        private void btnCancel_Click(object sender, RoutedEventArgs e) { Close(); }
        private void Minimize_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (maximizeIcon == null) return;
            bool maximized = WindowState == WindowState.Maximized;
            maximizeIcon.Data = Geometry.Parse(maximized
                ? "M3,1 L11,1 11,8 M1,3 L9,3 9,11 1,11 Z" : "M1,1 L11,1 11,10 1,10 Z");
            maximizeButton.ToolTip = maximized ? "Restore" : "Maximize";
            System.Windows.Automation.AutomationProperties.SetName(maximizeButton, maximized ? "Restore" : "Maximize");
            windowBorder.Padding = maximized ? new Thickness(6) : new Thickness(0);
        }
        private void Window_Closed(object sender, EventArgs e) { SaveSettings(); IsClosed = true; if (!busy) externalEvent.Dispose(); }
    }
}
