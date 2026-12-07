using System.Collections.Generic;
namespace CETools.Civil3D {
 internal sealed class ProductionSettingsDialogModel {
  internal ProductionSettingsDialogModel(string title,string description){}
  internal void AddPositiveDouble(string key,string group,string label,double value,string description){}
  internal void AddChoice(string key,string group,string label,string value,string description,IEnumerable<string> choices){}
  internal double Double(string key,double fallback){return fallback;}
  internal string Text(string key){return "PI vertices";}
 }
 internal static class DisciplineWorkflowDialogs {
  internal static bool EditSettings(ProductionSettingsDialogModel model){return false;}
  internal static bool Confirm(string title,string description){return false;}
 }
}
