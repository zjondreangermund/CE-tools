// Only CAD identities are doubled. The regression runs the production WinForms
// dialog and theme on Windows without loading Autodesk's native host libraries.
namespace Autodesk.AutoCAD.DatabaseServices
{
    internal readonly struct ObjectId : System.IEquatable<ObjectId>
    {
        private readonly int value;
        internal ObjectId(int value) { this.value = value; }
        public bool Equals(ObjectId other) { return value == other.value; }
        public override bool Equals(object obj) { return obj is ObjectId other && Equals(other); }
        public override int GetHashCode() { return value; }
    }
}
namespace CETools.Civil3D
{
    internal static class CeThemeStore
    {
        internal static string Theme = "Dark";
        internal static string Read() { return Theme; }
    }
}
