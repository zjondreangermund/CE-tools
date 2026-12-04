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
// Wall connection offsets are evaluated on the centre-to-centre target grade.
Equal(G.Interpolate(new G.Vertex(0, 100), new G.Vertex(60, 99.4), 0.5), 99.995);
Reject(() => G.Normalize(new[] { new G.Vertex(0, 100), new G.Vertex(40, 99), new G.Vertex(20, 98), new G.Vertex(60, 97) }));
Reject(() => G.Normalize(new[] { new G.Vertex(0, double.NaN), new G.Vertex(60, 98) }));
Reject(() => G.Normalize(new[] { new G.Vertex(0, 100), new G.Vertex(0, 98) }));
Reject(() => G.FitPipe(straight, 0, 0));
Console.WriteLine($"Pipe invert geometry: {passed} checks passed.");
