using Autodesk.AutoCAD.Runtime;
[assembly: CommandClass(typeof(CETools.Civil3D.PipeInvertProfilePolylineCommands))]
namespace CETools.Civil3D
{
    /// <summary>Supplied command using the shared themed picker and structure-centre calculations.</summary>
    public sealed class PipeInvertProfilePolylineCommands
    {
        [CommandMethod("CE_TOOLS", "CE_PIPEINVERTPROFILE", CommandFlags.Modal | CommandFlags.UsePickSet | CommandFlags.Redraw)]
        public void CreatePipeInvertProfile() { PipeInvertCommands.DrawSeparateProfile(); }
    }
}
