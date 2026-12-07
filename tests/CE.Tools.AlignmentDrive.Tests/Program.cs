using CETools.Civil3D;
int checks = 0;
void Check(bool ok, string why) { if (!ok) throw new Exception(why); checks++; }
void Equal(double a, double b) => Check(Math.Abs(a-b)<1e-7, $"Expected {b}, got {a}");
void Reject(Action a) { try { a(); } catch (InvalidOperationException) { checks++; return; } throw new Exception("Expected rejection"); }
var path = new DrivePath(new[] { new DriveSample(100, new DrivePoint(1000000, 7000000, 1100)), new DriveSample(130, new DrivePoint(1000030, 7000000, 1100)), new DriveSample(200, new DrivePoint(1000030, 7000040, 1100)) });
Equal(path.Length,70); Equal(path.At(50).Station,165); Equal(path.AtStation(165),50);
Equal(path.At(-100).Station,100); Equal(path.At(1000).Station,200);
Equal(path.Advance(0,1,36,1,false),10); Equal(path.Advance(0,1,36,1/0.3048,false),10/0.3048);
Equal(path.Advance(4,1,36,1,true),0); Equal(path.Advance(68,1,36,1,false),70);
Equal(path.Advance(25,2,0,1,false),25);
Reject(()=>path.Advance(0,-1,36,1,false)); Reject(()=>path.Advance(0,1,36,0,false));
Equal(path.Forward(70,false,2).Y,1); Equal(path.Forward(0,true,2).X,-1);
Reject(()=>new DrivePath(new[] {new DriveSample(0,new DrivePoint(0,0,0))}));
Reject(()=>new DrivePath(new[] {new DriveSample(0,new DrivePoint(0,0,0)),new DriveSample(0,new DrivePoint(1,0,0))}));
Reject(()=>new DrivePath(new[] {new DriveSample(0,new DrivePoint(0,0,0)),new DriveSample(1,new DrivePoint(double.NaN,0,0))}));
var options = new DriveOptions();
foreach (string view in DriveOptions.Views)
{
 options.View=view; options.Height=DriveOptions.DefaultHeight(view);
 foreach (bool reverse in new[]{false,true}) foreach(double distance in new[]{0.0,40,70})
 {
  options.Reverse=reverse;var camera=DriveCamera.Build(path,distance,options);
  Check(DrivePath.Finite(camera.Eye.X) && DrivePath.Finite(camera.Target.Z) && (camera.Eye-camera.Target).Length>0.1, "Finite camera at route ends and bends for every preset");
 }
}
options=new DriveOptions(); var eye=DriveCamera.Build(path,10,options).Eye;
Equal(eye.Z,1101.3); options.Height=2.8;Equal(DriveCamera.Build(path,10,options).Eye.Z,1102.8);
options.PanX=2;Equal(DriveCamera.Build(path,10,options).Eye.Y,6999998);
options=new DriveOptions {Yaw=90}; var turned=DriveCamera.Build(path,10,options);Check(turned.Target.Y<turned.Eye.Y,"Driver can look right");
options=new DriveOptions {Reverse=true};var reversed=DriveCamera.Build(path,10,options);Check(reversed.Target.X<reversed.Eye.X,"Reverse follows opposite heading");
var slope = new DrivePath(new[]{ new DriveSample(0,new DrivePoint(0,0,0)), new DriveSample(10,new DrivePoint(10,0,1)) });
Equal(slope.Length,Math.Sqrt(101));
Check(DriveCamera.Build(slope,5,new DriveOptions()).Target.Z>DriveCamera.Build(slope,5,new DriveOptions()).Eye.Z,"Driver camera follows actual grade");
Check(DriveOptions.Themes.SequenceEqual(new[]{"Town","City","Rural town","Informal","Industrial","Residential","Highway"}),"Every requested setting exists");
Console.WriteLine($"Alignment drive geometry: {checks} checks passed.");
