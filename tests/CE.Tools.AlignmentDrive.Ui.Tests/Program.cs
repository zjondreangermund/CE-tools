using System.Drawing;
using System.Windows.Forms;
using CETools.Civil3D;
internal static class Program
{
 private static int checks;
 private static void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;}
 private static T Find<T>(Form f,string name) where T:Control=>f.Controls.Find(name,true).OfType<T>().Single();
 [STAThread] private static void Main()
 {
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  foreach(string theme in new[]{"Dark","Light"})foreach(float scale in new[]{1f,1.5f})
  {
   CeThemeStore.Theme=theme;
   var a=new DriveChoice{Key=1,Name="Actual Road A",Start=0,End=100};a.Profiles.Add(new DriveChoice{Key=2,Name="Actual FG",Start=10,End=90});
   var b=new DriveChoice{Key=3,Name="Actual Road B",Start=200,End=400};b.Profiles.Add(new DriveChoice{Key=4,Name="FG B",Start=210,End=390});
   var state=new DriveOptions{Alignment=1};
   using(var form=new DriveSetupDialog(state,new[]{a,b},new[]{new DriveChoice{Key=-1,Name="None"},new DriveChoice{Key=5,Name="Actual road surface"}}))
   {
    if(scale!=1)form.Scale(new SizeF(scale,scale));Exception failure=null;
    form.Shown+=(s,e)=>form.BeginInvoke(new Action(()=>{try{
     Check(Find<ComboBox>(form,"Alignment").Text=="Actual Road A","Selected alignment defaults correctly");
     Check(Find<NumericUpDown>(form,"StartStation").Value==10 && Find<NumericUpDown>(form,"EndStation").Value==90,"Initial range follows real profile coverage");
     Find<ComboBox>(form,"Alignment").SelectedItem=b;
     Check(Find<ComboBox>(form,"DesignProfile").Text=="FG B","Alignment change refreshes actual profiles");
     Check(Find<NumericUpDown>(form,"StartStation").Value==210,"Range moves to new profile");
     Check(Find<ComboBox>(form,"Theme").Items.Count==7 && Find<ComboBox>(form,"Time").Items.Count==2,"All requested themes and independent day/night exist");
     Check(Find<ComboBox>(form,"Alignment").BackColor==(theme=="Light"?Color.White:Color.FromArgb(28,35,49)),"CE theme applied");
     Find<ComboBox>(form,"Camera").SelectedItem="Truck driver";Check(Find<NumericUpDown>(form,"Height").Value==2.8m,"Camera preset adjusts driver height");
     Find<NumericUpDown>(form,"StartStation").Value=220;Find<Button>(form,"PickAlignment").PerformClick();
    }catch(Exception ex){failure=ex;form.Close();}}));
    form.ShowDialog();if(failure!=null)throw failure;Check(form.PickAlignment && state.RangeStart==220,"Drawing pick preserves popup input");
   }
   using(var reopened=new DriveSetupDialog(state,new[]{a,b},new[]{new DriveChoice{Key=-1,Name="None"}}))Check(Find<NumericUpDown>(reopened,"StartStation").Value==220,"Reopened picker keeps station range");
   var path=new DrivePath(new[]{new DriveSample(0,new DrivePoint(0,0,0)),new DriveSample(100,new DrivePoint(100,0,0))});
   using(var form=new DriveControlDialog(state,path))
   {
    if(scale!=1)form.Scale(new SizeF(scale,scale));Exception failure=null;
    form.Shown+=(s,e)=>form.BeginInvoke(new Action(()=>{try{
     Find<Button>(form,"Play").PerformClick();Check(form.Playing,"Play starts live drive");
     Find<Button>(form,"NativeOrbit").PerformClick();Check(!form.Playing && form.FreeNavigation && form.NavigationCommand=="_.3DORBIT ","Orbit pauses follow and requests native navigation");
     Find<Button>(form,"Follow").PerformClick();Check(!form.FreeNavigation && form.Dirty,"Follow resumes camera ownership");
     Find<ComboBox>(form,"Time").SelectedItem="Night";Find<ComboBox>(form,"Theme").SelectedItem="Industrial";
     Check(state.Time=="Night" && state.Theme=="Industrial","Time and environment change independently");
     Find<NumericUpDown>(form,"PanX").Value=3;Find<NumericUpDown>(form,"Yaw").Value=45;Find<NumericUpDown>(form,"Lens").Value=60;
     Check(state.PanX==3 && state.Yaw==45 && state.Lens==60,"Pan/orbit/zoom update live state");
     Find<Button>(form,"RefreshRoute").PerformClick();Check(form.ReloadRequested && !form.Playing,"Refresh design pauses before re-reading sources");
     Check(Find<FlowLayoutPanel>(form,"DialogActions").Bottom<=form.ClientSize.Height,"Close/restore action fixed below scroll area");
     Find<Button>(form,"CloseDrive").PerformClick();Check(form.FinishRequested,"Close schedules safe CAD cleanup");
    }catch(Exception ex){failure=ex;}finally{form.AllowClose=true;form.Close();}}));
    form.ShowDialog();if(failure!=null)throw failure;
   }
  }
  Console.WriteLine($"Alignment drive Windows UI: {checks} checks passed (light/dark, normal/scaled).");
 }
}
