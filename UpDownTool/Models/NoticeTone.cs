namespace MEP_Coor_Element_ver1.UpDownTool
{
    public sealed class ToolWarningException : System.InvalidOperationException
    { public ToolWarningException(string message) : base(message) {} }
    public enum NoticeTone { Info, Success, Warning, Error }
}
