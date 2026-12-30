using System;
using System.Collections.Generic;

namespace WifiHeatMap1
{
    // Pure segmentation post-processing, independently testable without WPF or ONNX.
    internal static class RoomMaskRefinement
    {
        internal readonly record struct RoomEvidence(double Indoor, double Exterior, double Wall, double Peak);
        internal readonly record struct LabelSeed(int X, int Y, bool Indoor);

        internal static RoomEvidence GroupProbabilities(ReadOnlySpan<float> logits)
        {
            if (logits.Length != 12) throw new ArgumentException("Expected twelve room logits.");
            double max = double.NegativeInfinity;
            foreach (float value in logits)
            {
                if (!float.IsFinite(value)) throw new InvalidOperationException("Non-finite room logit.");
                max = Math.Max(max, value);
            }
            double inside = 0, outside = 0, wall = 0;
            for (int k = 0; k < logits.Length; k++)
            {
                double p = Math.Exp(logits[k] - max);
                if (k == 0 || k == 1) outside += p;
                else if (k == 2 || k == 8) wall += p;
                else inside += p;
            }
            double total = inside + outside + wall;
            return new RoomEvidence(inside / total, outside / total, wall / total, 1.0 / total);
        }

        internal static bool IsIndoor(RoomEvidence evidence) =>
            evidence.Indoor >= 0.55 && evidence.Peak >= 0.15 && evidence.Wall < 0.40;

        internal static bool IsBarrier(RoomEvidence evidence) =>
            evidence.Wall >= 0.40;

        // Recover complete bounded rooms using OCR labels, and prevent a terrace
        // label from wiping out rooms connected through imperfect wall predictions.
        // Unenclosed or ambiguous areas keep binary neural evidence.
        internal static void ReconcileLabels(bool[] mask, bool[] walls, int size,
            int ox, int oy, int iw, int ih, IReadOnlyList<LabelSeed> labels)
        {
            bool[] blocked = (bool[])walls.Clone();
            bool InBounds(int x, int y) => x >= ox && x < ox + iw && y >= oy && y < oy + ih;
            for (int y = oy; y < oy + ih; y++)
                for (int x = ox; x < ox + iw; x++)
                    if (walls[y*size+x])
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                if (InBounds(x+dx,y+dy)) blocked[(y+dy)*size+x+dx] = true;

            int[] componentId = new int[mask.Length];
            Array.Fill(componentId,-1);
            var components = new List<List<int>>();
            var touchesEdge = new List<bool>();
            var queue = new Queue<int>();
            for (int y = oy; y < oy + ih; y++)
                for (int x = ox; x < ox + iw; x++)
                {
                    int start = y*size+x;
                    if (blocked[start] || componentId[start] >= 0) continue;
                    int id = components.Count;
                    var component = new List<int>();
                    bool edge = false;
                    void Add(int xx,int yy)
                    {
                        if (!InBounds(xx,yy)) return;
                        int i = yy*size+xx;
                        if (blocked[i] || componentId[i] >= 0) return;
                        componentId[i] = id;
                        queue.Enqueue(i);
                    }
                    Add(x,y);
                    while (queue.Count > 0)
                    {
                        int cell = queue.Dequeue(), xx = cell % size, yy = cell / size;
                        component.Add(cell);
                        edge |= xx == ox || xx == ox+iw-1 || yy == oy || yy == oy+ih-1;
                        Add(xx-1, yy); Add(xx+1, yy); Add(xx, yy-1); Add(xx, yy+1);
                    }
                    components.Add(component);
                    touchesEdge.Add(edge);
                }

            var insideLabels = new int[components.Count];
            var outsideLabels = new int[components.Count];
            foreach (var label in labels)
            {
                if (!InBounds(label.X,label.Y)) continue;
                int id = componentId[label.Y*size+label.X];
                if (id < 0)
                {
                    // Text can land on a predicted icon/wall; use the nearest
                    // open pixel, but never search across a whole room.
                    int bestDistance = int.MaxValue;
                    for (int dy=-4;dy<=4;dy++)
                        for (int dx=-4;dx<=4;dx++)
                        {
                            int x=label.X+dx,y=label.Y+dy,dist=dx*dx+dy*dy;
                            if (!InBounds(x,y) || dist>=bestDistance || componentId[y*size+x]<0) continue;
                            id=componentId[y*size+x]; bestDistance=dist;
                        }
                }
                if (id < 0) continue;
                if (label.Indoor) insideLabels[id]++; else outsideLabels[id]++;
            }

            for (int id = 0; id < components.Count; id++)
            {
                var component = components[id];
                // Conflicting labels signal that walls leaked. Do not flood-fill
                // either direction; let the neural mask and manual review decide.
                if (insideLabels[id] > 0 && outsideLabels[id] > 0) continue;
                if (insideLabels[id] > 0 && !touchesEdge[id] &&
                    component.Count <= iw * ih * 0.45)
                    foreach (int cell in component) mask[cell] = true;
                else if (outsideLabels[id] > 0 && !touchesEdge[id] &&
                    component.Count <= iw * ih * 0.45)
                    foreach (int cell in component) mask[cell] = false;
                // Edge-connected outdoor areas are often huge due to open
                // boundaries; never erase all connected rooms solely from OCR.
            }
            for (int i=0;i<mask.Length;i++) if (walls[i]) mask[i]=false;
        }
    }
}
