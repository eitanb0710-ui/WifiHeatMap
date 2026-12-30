
using System;
using System.Collections.Generic;
using System.Windows;

namespace WifiHeatMap1
{
    public sealed class RouterOptimizationResult
    {
        public Point BestPosition { get; init; }
        public double BestCoveragePercent { get; init; }
        public double? PreviousCoveragePercent { get; init; }
        public int CandidateCount { get; init; }
        public int EvaluationPointCount { get; init; }
        public string DetectionMode { get; init; } = "Unknown";
    }

    public static class RouterOptimizer
    {
        public static RouterOptimizationResult FindBest(
            double width,
            double height,
            IReadOnlyList<WallSegment> walls,
            double mapUnitsPerMeter,
            double targetRssi,
            Point? currentRouter,
            System.Windows.Media.Imaging.BitmapSource floorPlan)
        {
            return FindBest(width,height,walls,mapUnitsPerMeter,targetRssi,currentRouter,floorPlan,null);
        }

        internal static RouterOptimizationResult FindBest(double width,double height,
            IReadOnlyList<WallSegment> walls,double mapUnitsPerMeter,double targetRssi,
            Point? currentRouter,System.Windows.Media.Imaging.BitmapSource floorPlan,IndoorAreaMask? approvedMask)
        {
            if (width <= 0 ||
                height <= 0 ||
                mapUnitsPerMeter <= 0)
            {
                throw new ArgumentException(
                    "Invalid floor plan or calibration.");
            }

            var indoor = approvedMask ?? IndoorAreaMask.Detect(floorPlan, width, height, walls);
            double aspect = width / height;

            int candidateColumns = Math.Clamp(
                (int)Math.Round(Math.Sqrt(240 * aspect)),
                8, 30);

            int candidateRows = Math.Clamp(
                (int)Math.Round(240.0 / candidateColumns),
                8, 30);

            int sampleColumns = Math.Clamp(
                (int)Math.Round(Math.Sqrt(600 * aspect)),
                12, 40);

            int sampleRows = Math.Clamp(
                (int)Math.Round(600.0 / sampleColumns),
                12, 40);

            List<Point> receivers = new();

            for (int y = 0; y < sampleRows; y++)
            {
                for (int x = 0; x < sampleColumns; x++)
                {
                    Point receiver = new Point(
                        (x + 0.5) * width / sampleColumns,
                        (y + 0.5) * height / sampleRows);
                    if (indoor.Contains(receiver)) receivers.Add(receiver);
                }
            }

            if (receivers.Count == 0)
                throw new InvalidOperationException("No indoor receiver points detected.");

            double? previous = currentRouter.HasValue
                ? Score(
                    currentRouter.Value,
                    receivers,
                    walls,
                    mapUnitsPerMeter,
                    targetRssi)
                : null;

            // Evolutionary search with elitism, crossover and mutation.
            const int populationSize = 32;
            const int generations = 20;
            const int eliteCount = 4;
            Random random = new Random(42);
            Point best = default;
            double bestCoverage = -1;
            double bestMeanRssi = double.NegativeInfinity;
            int evaluated = 0;

            bool Eligible(Point p)
            {
                if (!indoor.Contains(p)) return false;
                foreach (WallSegment wall in walls)
                    if (DistanceToSegment(p, wall.Start, wall.End)
                        < 0.35 * mapUnitsPerMeter)
                        return false;
                return true;
            }

            var population = new List<(Point position, double coverage, double mean)>();

            void AddCandidate(Point p)
            {
                if (!Eligible(p)) return;
                var score = Evaluate(p, receivers, walls, mapUnitsPerMeter, targetRssi);
                evaluated++;
                population.Add((p, score.coverage, score.mean));
                if (score.coverage > bestCoverage ||
                    (score.coverage == bestCoverage && score.mean > bestMeanRssi))
                {
                    best = p;
                    bestCoverage = score.coverage;
                    bestMeanRssi = score.mean;
                }
            }

            if (currentRouter is Point current &&
                current.X >= 0 && current.X <= width &&
                current.Y >= 0 && current.Y <= height)
                AddCandidate(current);

            // Preserve the original grid search as a reliable baseline.
            for (int row = 0; row < candidateRows; row++)
                for (int col = 0; col < candidateColumns; col++)
                    AddCandidate(new Point(
                        (col + 0.5) * width / candidateColumns,
                        (row + 0.5) * height / candidateRows));

            for (int generation = 0; generation < generations && population.Count > 0; generation++)
            {
                population.Sort((a, b) =>
                {
                    int comparison = b.coverage.CompareTo(a.coverage);
                    return comparison != 0 ? comparison : b.mean.CompareTo(a.mean);
                });
                var parents = population.GetRange(0, Math.Min(eliteCount, population.Count));
                population = new List<(Point position, double coverage, double mean)>(parents);
                double mutation = 0.15 * (1.0 - (double)generation / generations) + 0.005;

                // Bounded attempts prevent an infinite loop on crowded floor plans.
                for (int attempt = 0; attempt < populationSize * 5 &&
                    population.Count < populationSize; attempt++)
                {
                    Point a = parents[random.Next(parents.Count)].position;
                    Point b = parents[random.Next(parents.Count)].position;
                    double mix = random.NextDouble();
                    Point child = random.NextDouble() < 0.1
                        ? new Point(random.NextDouble() * width, random.NextDouble() * height)
                        : new Point(
                            Math.Clamp(a.X * mix + b.X * (1 - mix) +
                                (random.NextDouble() * 2 - 1) * width * mutation, 0, width),
                            Math.Clamp(a.Y * mix + b.Y * (1 - mix) +
                                (random.NextDouble() * 2 - 1) * height * mutation, 0, height));
                    AddCandidate(child);
                }
            }

            if (evaluated == 0)
            {
                throw new InvalidOperationException(
                    "No eligible router positions were found. " +
                    "Check wall geometry or scale.");
            }

            return new RouterOptimizationResult
            {
                BestPosition = best,
                BestCoveragePercent = bestCoverage,
                PreviousCoveragePercent = previous,
                CandidateCount = evaluated,
                DetectionMode = indoor.DetectionMode,
                EvaluationPointCount = receivers.Count
            };
        }

        private static double Score(
            Point router,
            List<Point> receivers,
            IReadOnlyList<WallSegment> walls,
            double scale,
            double target)
        {
            return Evaluate(
                router,
                receivers,
                walls,
                scale,
                target).coverage;
        }

        private static (double coverage, double mean) Evaluate(
            Point router,
            List<Point> receivers,
            IReadOnlyList<WallSegment> walls,
            double scale,
            double target)
        {
            int covered = 0;
            double total = 0;

            foreach (Point receiver in receivers)
            {
                double rssi = HeatMapRenderer.PredictRssi(
                    router,
                    receiver,
                    walls,
                    scale);

                if (rssi >= target)
                    covered++;

                total += rssi;
            }

            return (
                100.0 * covered / receivers.Count,
                total / receivers.Count);
        }

        private static double DistanceToSegment(
            Point p,
            Point a,
            Point b)
        {
            Vector ab = b - a;
            double squareLength = ab.LengthSquared;

            if (squareLength <= 1e-12)
                return (p - a).Length;

            double t = Math.Clamp(
                Vector.Multiply(p - a, ab) / squareLength,
                0, 1);

            return (p - (a + t * ab)).Length;
        }
    }
}
