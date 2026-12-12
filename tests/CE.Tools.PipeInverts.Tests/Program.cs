using CETools.Civil3D;
using G = CETools.Civil3D.InvertProfileGeometry;

int passed = 0;
void Equal(double actual, double expected) {
    if (Math.Abs(actual - expected) > 1e-7) throw new Exception($"Expected {expected}, got {actual}");
    passed++;
}
void Reject(Action action) {
    try { action(); } catch (InvalidOperationException) { passed++; return; }
    throw new Exception("Expected rejection");
}
var source = new[] { new G.Vertex(0, 114.5), new G.Vertex(60, 113.9), new G.Vertex(120, 113.3),
    new G.Vertex(180, 113.1), new G.Vertex(180, 111.1), new G.Vertex(240, 110.6) };
foreach (var vertices in new[] { source.AsEnumerable(), source.Reverse() }) {
    var points = G.Normalize(vertices);
    var incoming = G.FitPipe(points, 120, 180);
    var outgoing = G.FitPipe(points, 180, 240);
    Equal(incoming.Item2, 113.1); Equal(outgoing.Item1, 111.1);
    var reversePipe = G.FitPipe(points, 240, 180);
    Equal(reversePipe.Item1, 110.6); Equal(reversePipe.Item2, 111.1);
    Equal(G.At(points, 30, 60), 114.2);
    Reject(() => G.FitPipe(points, 120, 240)); // drop inside an unsplit pipe
    Reject(() => G.FitPipe(points, -10, 60)); // no extrapolation beyond target
}
var straight = G.Normalize(new[] { new G.Vertex(0, 100), new G.Vertex(30, 99.7), new G.Vertex(60, 99.4) });
Equal(G.FitPipe(straight, 0, 60).Item2, 99.4);
var kink = G.Normalize(new[] { new G.Vertex(0, 100), new G.Vertex(30, 99.8), new G.Vertex(60, 98) });
Reject(() => G.FitPipe(kink, 0, 60));
var kinkFit = G.FitPipe(kink, 0, 60, true, out double kinkDeviation);
Equal(kinkFit.Item1, 100); Equal(kinkFit.Item2, 98); Equal(kinkDeviation, .8);
var dropFit = G.FitPipe(G.Normalize(source.Reverse()), 240, 120, true, out double dropDeviation);
Equal(dropFit.Item1, 110.6); Equal(dropFit.Item2, 113.3);
Equal(dropDeviation, 1.15);
var atDrop = G.FitPipe(G.Normalize(source), 180, 240, true, out double atDropDeviation);
Equal(atDrop.Item1, 111.1); Equal(atDropDeviation, 0);
Reject(() => G.FitPipe(kink, -5, 60, true, out _));
Equal(G.JunctionLevel(G.Normalize(source),180),111.1);
Equal(G.JunctionLevel(G.Normalize(source),240),110.6);
Equal(G.JunctionLevel(G.Normalize(source),30),114.2);
var branch = G.FitConnection(20,-1,21,98,97,101,null);
Equal(branch.Item1,101-4.0/21); Equal(branch.Item2,97);
var reverseBranch = G.FitConnection(20,-1,21,98,97,null,96);
Equal(reverseBranch.Item1,98); Equal(reverseBranch.Item2,98-40.0/21);
var both = G.FitConnection(20,-1,21,98,97,100,99);
Equal(both.Item1,100-1.0/22); Equal(both.Item2,99+1.0/22);
// Wall connection offsets are evaluated on the centre-to-centre target grade.
Equal(G.Interpolate(new G.Vertex(0, 100), new G.Vertex(60, 99.4), 0.5), 99.995);
Reject(() => G.Normalize(new[] { new G.Vertex(0, 100), new G.Vertex(40, 99), new G.Vertex(20, 98), new G.Vertex(60, 97) }));
Reject(() => G.Normalize(new[] { new G.Vertex(0, double.NaN), new G.Vertex(60, 98) }));
Reject(() => G.Normalize(new[] { new G.Vertex(0, 100), new G.Vertex(0, 98) }));
Reject(() => G.FitPipe(straight, 0, 0));

// Interior-calibrated transforms must work beyond every graph edge and preserve
// real elevations despite exaggeration, a reversed station axis or rotation.
var frame = new G.Frame(100, 900, 1000, 2000, 100, 1100, 2000, 10, 1000, 2050);
var outside = frame.FromXY(900, 1950);
Equal(outside.Station, 0); Equal(outside.Elevation, 890);
var rotated = new G.Frame(100, 900, 1000, 2000, 100, 1000, 2100, 10, 950, 2000);
var rotatedPoint = rotated.FromXY(950, 1950);
Equal(rotatedPoint.Station, 50); Equal(rotatedPoint.Elevation, 910);
var reversed = new G.Frame(100, 900, 1000, 2000, 100, 900, 2000, 10, 1000, 2050);
Equal(reversed.FromXY(1150, 1950).Station, -50);
Equal(frame.StationScale, 1); Equal(frame.ElevationScale, 5);
Reject(() => new G.Frame(0, 0, 0, 0, 100, 0, 0, 10, 0, 0));

// Both endpoints can be outside a view while the intervening target crosses it.
var extended = G.Normalize(new[] { new G.Vertex(-50, 100), new G.Vertex(150, 98) });
Equal(G.OverlapLength(extended, frame, 0, 100, 90, 110), Math.Sqrt(10000 + 25));
var clipped = G.ClipStations(extended, 0, 100);
Equal(clipped[0].Station, 0); Equal(clipped[0].Elevation, 99.5);
Equal(clipped.Last().Station, 100); Equal(clipped.Last().Elevation, 98.5);
Equal(G.FitPipe(clipped, 20, 80).Item1, 99.3);
Equal(G.FitPipe(clipped, 20, 80).Item2, 98.7);
var nearBorder = G.Normalize(new[] { new G.Vertex(-50, 89.5), new G.Vertex(150, 89.5) });
Equal(G.OverlapLength(nearBorder, frame, 0, 100, 90, 110), 0);
// Five plotted drawing units correspond to one elevation unit at 5x exaggeration.
Equal(G.OverlapLength(nearBorder, frame, -5, 105, 89, 111), 110);
var farAway = G.Normalize(new[] { new G.Vertex(-50, 80), new G.Vertex(150, 80) });
Equal(G.OverlapLength(farAway, frame, -5, 105, 89, 111), 0);
var clippedDrop = G.ClipStations(G.Normalize(source), 60, 240);
Equal(G.FitPipe(clippedDrop, 120, 180).Item2, 113.1);
Equal(G.FitPipe(clippedDrop, 180, 240).Item1, 111.1);
// A vertical segment just outside the clipping edge cannot cause division by zero.
var outsideDrop = G.Normalize(new[] { new G.Vertex(-0.00005, 100), new G.Vertex(-0.00005, 98), new G.Vertex(60, 97) });
Equal(G.ClipStations(outsideDrop, 0, 60)[0].Station, 0);

// Mixed picks: label -> profile graphic -> model part, spanning labels, noise,
// unchecked-view parts and cyclic references. Only unique eligible parts survive.
var refs = new Dictionary<int, int[]> {
    [10] = new[] { 11 }, [11] = new[] { 1 }, [12] = new[] { 1, 2 },
    [20] = Array.Empty<int>(), [30] = new[] { 31 }, [31] = new[] { 30 }
};
IEnumerable<int> Links(int id) => refs.TryGetValue(id, out var links) ? links : Array.Empty<int>();
var recognized = G.ResolveParts(new[] { 10, 12, -1, 3, 30 }, id => id == 1 || id == 2, Links, out int ignored);
Equal(recognized.Count, 2); Equal(ignored, 3);
if (!recognized.SetEquals(new[] { 1, 2 })) throw new Exception("Incorrect resolved model parts");
Equal(G.ResolveParts(new[] { 1, 10, 11 }, id => id == 1, Links, out ignored).Count, 1);
Equal(ignored, 0);
Equal(G.ResolveParts(new[] { 20 }, id => id == 1 || id == 2, Links, out ignored).Count, 0);
Equal(ignored, 1);
var junctionDrop = G.DropExtents(new[] { 100.0, 98.5, 99.0, 98.5 });
Equal(junctionDrop.Item1, 100); Equal(junctionDrop.Item2, 98.5);
Equal(G.DropExtents(new[] { 100.0, 100.00001 }) == null ? 1 : 0, 1);
Equal(G.DropExtents(new[] { 100.0 }) == null ? 1 : 0, 1);
Reject(() => G.DropExtents(new[] { double.NaN, 99.0 }));
// Pipes drawn in a secondary alignment's long section must still be included.
Equal(PipeInvertProfileScope.MatchesView(new[] { 20, 30 }, 20, false) ? 1 : 0, 1);
Equal(PipeInvertProfileScope.MatchesView(new[] { 20, 30 }, 30, false) ? 1 : 0, 1);
Equal(PipeInvertProfileScope.MatchesView(new[] { 20 }, 10, true) ? 1 : 0, 0);
Equal(PipeInvertProfileScope.MatchesView(Array.Empty<int>(), 10, true) ? 1 : 0, 1);
Equal(PipeInvertProfileScope.MatchesView<int>(null, 10, true) ? 1 : 0, 1);
Equal(PipeInvertProfileScope.MatchesView(Array.Empty<int>(), 10, false) ? 1 : 0, 0);
var connections = new Dictionary<int, int[]> { [10] = new[] { 1, 2 }, [20] = new[] { 2, 3 } };
IEnumerable<int> Connected(int id) => connections.TryGetValue(id, out var ids) ? ids : Array.Empty<int>();
bool IsPipe(int id) => id >= 1 && id <= 3;
var structurePipes = PipeInvertProfileScope.ResolvePipes(new[] { 10 }, IsPipe, Connected);
if (!structurePipes.SetEquals(new[] { 1, 2 })) throw new Exception("Structure-only selection lost its connected pipes");
passed++;
var combined = PipeInvertProfileScope.ResolvePipes(new[] { 1, 10, 20, 999 }, IsPipe, Connected);
if (!combined.SetEquals(new[] { 1, 2, 3 })) throw new Exception("Direct/connected pipes were not deduplicated");
passed++;
Equal(PipeInvertProfileScope.ResolvePipes(new[] { 999 }, IsPipe, Connected).Count, 0);
Console.WriteLine($"Pipe invert geometry: {passed} checks passed.");
