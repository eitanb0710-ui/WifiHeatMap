using System;
using System.Collections.Generic;

namespace WifiHeatMap1
{
    // Pure segmentation post-processing, independently testable without WPF or ONNX.
    internal static class RoomMaskRefinement
    {
        internal readonly record struct RoomEvidence(double Indoor, double Exterior, double Wall, double Peak);
        internal readonly record struct LabelSeed(int X, int Y, bool Include, bool Amenity = false);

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
            int ox, int oy, int iw, int ih, IReadOnlyList<LabelSeed> labels, bool[]? excluded = null)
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
                if (label.Include) insideLabels[id]++; else outsideLabels[id]++;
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
                    foreach (int cell in component)
                    {
                        mask[cell] = false;
                        if (excluded != null) excluded[cell] = true;
                    }
                // Edge-connected outdoor areas are often huge due to open
                // boundaries; never erase all connected rooms solely from OCR.
            }
            for (int i=0;i<mask.Length;i++) if (walls[i]) mask[i]=false;
        }

        // The network predicts room types, not the property boundary. Fill
        // supported gaps between indoor regions, then include labeled outdoor
        // amenities inside a local envelope of reliable building evidence.
        // Never expand every outdoor pixel or flood an image-edge component.
        internal static void CompleteCoverage(bool[] mask, bool[] walls, int size,
            int ox, int oy, int iw, int ih, IReadOnlyList<LabelSeed> labels, bool[]? excluded = null)
        {
            bool Eligible(int i) => !walls[i] && (excluded == null || !excluded[i]);
            int minRun = Math.Max(3, iw / 120);
            int[] left = new int[ih], right = new int[ih];
            Array.Fill(left, -1);
            Array.Fill(right, -1);
            // Only sustained runs may define an outer boundary. A few isolated
            // model pixels in a garden or pool do not set the property extent.
            for (int row = 0; row < ih; row++)
            {
                int y = oy + row;
                int start = 0;
                while (start < iw)
                {
                    while (start < iw && (!mask[y * size + ox + start] ||
                        !Eligible(y * size + ox + start))) start++;
                    int end = start;
                    while (end < iw && mask[y * size + ox + end] &&
                        Eligible(y * size + ox + end)) end++;
                    if (end - start >= minRun)
                    {
                        if (left[row] < 0) left[row] = ox + start;
                        right[row] = ox + end - 1;
                    }
                    if (end == iw) break;
                    start = end + 1;
                }
            }

            // Repair gaps in the same row between supported room segments,
            // including dining rooms misclassified as exterior. Do not connect
            // widely separated buildings unless an amenity label supports it.
            int horizontalGap = Math.Max(3, (int)(iw * 0.28));
            for (int row = 0; row < ih; row++)
            {
                if (left[row] < 0) continue;
                int y=oy+row, previous=-1;
                for (int x=left[row]; x<=right[row]; x++)
                {
                    int i=y*size+x;
                    if (!mask[i] || !Eligible(i)) continue;
                    if (previous>=0 && x-previous-1<=horizontalGap)
                        for (int xx=previous+1;xx<x;xx++)
                            if (Eligible(y*size+xx)) mask[y*size+xx]=true;
                    previous=x;
                }
            }

            // Close smaller vertical holes as well; this is not unrestricted
            // morphological dilation beyond the coverage outline.
            int verticalGap=Math.Max(3,(int)(ih*0.12));
            for (int x=ox;x<ox+iw;x++)
            {
                int previous=-1;
                for(int y=oy;y<oy+ih;y++)
                {
                    int i=y*size+x;
                    if (!mask[i] || !Eligible(i)) continue;
                    if(previous>=0 && y-previous-1<=verticalGap)
                        for(int yy=previous+1;yy<y;yy++)
                            if(Eligible(yy*size+x)) mask[yy*size+x]=true;
                    previous=y;
                }
            }

            int radiusY=Math.Max(4,(int)Math.Ceiling(ih*0.26));
            int marginX=Math.Max(2,(int)Math.Ceiling(iw*0.06));
            int reachX=Math.Max(3,(int)Math.Ceiling(iw*0.18));

            foreach(var label in labels)
            {
                if(!label.Include || !label.Amenity) continue;
                int center=label.Y-oy;
                if(center<0 || center>=ih || label.X<ox || label.X>=ox+iw) continue;
                int first=Math.Max(0,center-radiusY), last=Math.Min(ih-1,center+radiusY);
                int localLeft=int.MaxValue,localRight=int.MinValue;
                for(int row=first;row<=last;row++)
                    if(left[row]>=0)
                    {
                        localLeft=Math.Min(localLeft,left[row]);
                        localRight=Math.Max(localRight,right[row]);
                    }
                if(localLeft==int.MaxValue ||
                    label.X<localLeft-marginX || label.X>localRight+marginX) continue;
                int amenityLeft=Math.Max(ox,Math.Max(localLeft,label.X-reachX));
                int amenityRight=Math.Min(ox+iw-1,Math.Min(localRight,label.X+reachX));
                // An immediately adjacent balcony/porch may extend slightly
                // beyond the room outline, but not into unbounded surroundings.
                amenityLeft=Math.Min(amenityLeft,label.X);
                amenityRight=Math.Max(amenityRight,label.X);

                for(int row=first;row<=last;row++)
                {
                    if(left[row]<0) continue; // no evidence of property at this height
                    int from=Math.Min(left[row],amenityLeft);
                    int to=Math.Max(right[row],amenityRight);
                    // The label must be reasonably close to the row footprint.
                    if(label.X<left[row]-iw*0.40 || label.X>right[row]+iw*0.55) continue;
                    int y=oy+row;
                    // Extend toward the amenity only, not the opposite side.
                    if(label.X>=left[row] && label.X<=right[row])
                    {
                        from=left[row];
                        to=right[row];
                    }
                    else if(label.X>right[row]) from=left[row];
                    else to=right[row];
                    for(int x=from;x<=to;x++)
                    {
                        int i=y*size+x;
                        if(Eligible(i)) mask[i]=true;
                    }
                }
            }
            for(int i=0;i<mask.Length;i++) if(!Eligible(i)) mask[i]=false;
        }
    }
}
