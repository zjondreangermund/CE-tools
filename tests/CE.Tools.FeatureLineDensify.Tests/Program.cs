using CETools.Civil3D;
using P=CETools.Civil3D.FeatureLineIntervalPlanner;
int checks=0;
void Check(bool value,string why){if(!value)throw new Exception(why);checks++;}
void Equal(double a,double b,double tolerance=1e-9)=>Check(Math.Abs(a-b)<=tolerance,$"Expected {b}, got {a}");
void Reject(Action a){try{a();}catch(InvalidOperationException){checks++;return;}throw new Exception("Expected rejection");}
const double tol=0.0001;
var stations=P.Stations(5.2,0.5,tol);
Check(stations.SequenceEqual(new[]{0.5,1,1.5,2,2.5,3,3.5,4,4.5,5}),"Fixed 0.5 m grid and shorter end remainder");
Equal(P.Stations(5,0.5,tol).Last(),4.5);
Check(P.Stations(0.4,0.5,tol).Count==0,"Short line does not create endpoints");
Equal(P.Stations(1000.01,0.1,tol).Last(),1000); // no repeated-addition drift
Reject(()=>P.Stations(double.NaN,0.5,tol));Reject(()=>P.Stations(10,double.PositiveInfinity,tol));Reject(()=>P.Stations(10,0,tol));Reject(()=>P.Stations(100001,0.5,tol));
var existing=new[]{new FeatureLineIntervalPoint{Station=0,IsPi=true,Index=0},new FeatureLineIntervalPoint{Station=0.5,IsPi=false,Index=1},new FeatureLineIntervalPoint{Station=1,IsPi=false,Index=2},new FeatureLineIntervalPoint{Station=1.3,IsPi=true,Index=3},new FeatureLineIntervalPoint{Station=2.2,IsPi=true,Index=4}};
var targets=P.Targets(2.2,0.5,tol,existing,true);
Check(targets.Count==4 && targets.Count(t=>t.Promote)==2,"Elevation-only vertices at grid locations must become PI vertices");
Check(targets[0].ExistingIndex==1 && targets[1].ExistingIndex==2,"Promotion retains the original elevation-control identity in the plan");
Check(targets.Select(t=>t.Station).SequenceEqual(new[]{0.5,1,1.5,2}),"Off-grid PI at 1.3 does not reset grid or redistribute spacing");
var elevation=P.Targets(2.2,0.5,tol,existing,false);
Check(elevation.Select(t=>t.Station).SequenceEqual(new[]{1.5,2}),"Elevation-only mode retains existing point types");
var final=existing.Concat(targets.Select((t,i)=>new FeatureLineIntervalPoint{Station=t.Station,IsPi=true,Index=10+i}));
Check(P.Targets(2.2,0.5,tol,final,true).Count==0,"Repeating PI densification is idempotent");
Check(P.Targets(2.2,0.5,tol,existing.Reverse(),true).Count==4,"Native point enumeration order cannot alter the plan");
Check(P.Targets(1.2,0.5,tol,new[]{new FeatureLineIntervalPoint{Station=0.50005,IsPi=true}},true).Select(t=>t.Station).SequenceEqual(new[]{1.0}),"Existing PI within native tolerance is reused");
Equal(P.DrawingUnitsPerMetre("Metres"),1);Equal(P.DrawingUnitsPerMetre("Millimetres"),1000);Equal(P.DrawingUnitsPerMetre("Feet")*0.3048,1);Equal(P.DrawingUnitsPerMetre("Inches")*0.0254,1);
Reject(()=>P.DrawingUnitsPerMetre("Unknown"));
// A steep grade must not shorten the horizontal interval. A 3D-distance sampler
// would advance only 0.353553... in plan on a 1:1 slope.
var horizontal=P.Stations(10,0.5,tol);Equal(horizontal[0],0.5);Check(Math.Abs(0.5/Math.Sqrt(2)-horizontal[0])>0.1,"Plan spacing is independent of slope");
// Reverse-order subdivision on clockwise, counterclockwise and major arcs:
// each new arc retains the original radius and all included angles sum exactly.
foreach(double original in new[]{0.0,Math.Tan(Math.PI/8),-Math.Tan(Math.PI/8),1.5,-1.5})
{
 double start=1.3,length=original==0?12:Math.Abs(4*Math.Atan(original))*10,end=start+length,remaining=end;
 double sum=0,lastPrefix=original;
 foreach(double station in P.Stations(end,0.5,tol).Where(s=>s>start+tol).Reverse())
 {
  var split=P.SplitBulge(original,start,end,remaining,station);
  Equal(4*Math.Atan(split.Item1)+4*Math.Atan(split.Item2),4*Math.Atan(lastPrefix));
  if(original!=0)
  {
   double angle=Math.Abs(4*Math.Atan(split.Item2)),arc=remaining-station;
   Equal(arc/angle,10,1e-7);
   double chord=20*Math.Sin(angle/2);Equal(chord/(2*Math.Sin(angle/2)),10,1e-7);
  }
  else {Equal(split.Item1,0);Equal(split.Item2,0);}
  sum+=4*Math.Atan(split.Item2);lastPrefix=split.Item1;remaining=station;
 }
 Equal(sum+4*Math.Atan(lastPrefix),4*Math.Atan(original),1e-8);
}
Reject(()=>P.SplitBulge(0.4,0,5,3,4));
Console.WriteLine($"Feature-line interval planner: {checks} checks passed.");
