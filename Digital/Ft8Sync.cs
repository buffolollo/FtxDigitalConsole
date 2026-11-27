// Ported from the MIT-licensed kgoba/ft8_lib reference implementation:
//   https://github.com/kgoba/ft8_lib (ft8/decode.c, ft8/decode.h)
// Copyright (c) Karlis Goba, YL3JG. MIT license.

namespace FtxDigitalConsole.Digital;

/// <summary>
/// Costas-symbol synchronizer ported from ft8_lib ft8/decode.c
/// (ft8_sync_score, ft4_sync_score, ftx_find_candidates and the min-heap helpers).
/// </summary>
internal static class Ft8Sync
{
    /// <summary>
    /// Locate the strongest candidate time/frequency offsets in a waterfall.
    /// The result is ordered by descending sync score.
    /// </summary>
    public static List<Ft8Candidate> FindCandidates(Ft8Waterfall wf, int maxCandidates, int minScore)
    {
        ArgumentNullException.ThrowIfNull(wf);
        var result = new List<Ft8Candidate>();
        if (maxCandidates <= 0)
            return result;

        bool isFt4 = wf.Protocol == Ft8Protocol.Ft4;
        int numTones = isFt4 ? 4 : 8;
        var heap = new Ft8Candidate[maxCandidates];
        int heapSize = 0;

        // Deliberately allow offsets beyond the signal boundaries: partial
        // messages (missing the first or last Costas group) are still useful.
        for (int timeSub = 0; timeSub < wf.TimeOsr; timeSub++)
        {
            for (int freqSub = 0; freqSub < wf.FreqOsr; freqSub++)
            {
                for (int timeOffset = -10; timeOffset < 20; timeOffset++)
                {
                    for (int freqOffset = 0; freqOffset + numTones - 1 < wf.NumBins; freqOffset++)
                    {
                        var candidate = new Ft8Candidate
                        {
                            TimeSub = timeSub,
                            FreqSub = freqSub,
                            TimeOffset = timeOffset,
                            FreqOffset = freqOffset
                        };

                        candidate.Score = isFt4
                            ? Ft4SyncScore(wf, candidate)
                            : Ft8SyncScore(wf, candidate);
                        if (candidate.Score < minScore)
                            continue;

                        // Min-heap: root is the weakest retained candidate.
                        if (heapSize == maxCandidates && candidate.Score > heap[0].Score)
                        {
                            heapSize--;
                            heap[0] = heap[heapSize];
                            HeapifyDown(heap, heapSize);
                        }

                        if (heapSize < maxCandidates)
                        {
                            heap[heapSize] = candidate;
                            heapSize++;
                            HeapifyUp(heap, heapSize);
                        }
                    }
                }
            }
        }

        // Turn the min-heap into a descending-ordered list.
        int unsorted = heapSize;
        while (unsorted > 1)
        {
            (heap[0], heap[unsorted - 1]) = (heap[unsorted - 1], heap[0]);
            unsorted--;
            HeapifyDown(heap, unsorted);
        }

        for (int i = 0; i < heapSize; i++)
            result.Add(heap[i]);
        return result;
    }

    private static int GetCandidateOffset(Ft8Waterfall wf, Ft8Candidate candidate)
    {
        int offset = candidate.TimeOffset;
        offset = (offset * wf.TimeOsr) + candidate.TimeSub;
        offset = (offset * wf.FreqOsr) + candidate.FreqSub;
        return (offset * wf.NumBins) + candidate.FreqOffset;
    }

    private static int Ft8SyncScore(Ft8Waterfall wf, Ft8Candidate candidate)
    {
        int score = 0;
        int numAverage = 0;
        int magBase = GetCandidateOffset(wf, candidate);
        var mag = wf.Mag;

        // Sync symbols at relative blocks 0-6, 36-42 and 72-78.
        for (int m = 0; m < 3; m++)
        {
            for (int k = 0; k < 7; k++)
            {
                int block = (36 * m) + k;
                int blockAbs = candidate.TimeOffset + block;
                if (blockAbs < 0) continue;
                if (blockAbs >= wf.NumBlocks) break;

                int p = magBase + (block * wf.BlockStride);
                int sm = Ft8Constants.kFT8_Costas[k];

                if (sm > 0)
                {
                    score += mag[p + sm] - mag[p + sm - 1];
                    numAverage++;
                }
                if (sm < 7)
                {
                    score += mag[p + sm] - mag[p + sm + 1];
                    numAverage++;
                }
                if (k > 0 && blockAbs > 0)
                {
                    score += mag[p + sm] - mag[p + sm - wf.BlockStride];
                    numAverage++;
                }
                if (k + 1 < 7 && blockAbs + 1 < wf.NumBlocks)
                {
                    score += mag[p + sm] - mag[p + sm + wf.BlockStride];
                    numAverage++;
                }
            }
        }

        return numAverage > 0 ? score / numAverage : 0;
    }

    private static int Ft4SyncScore(Ft8Waterfall wf, Ft8Candidate candidate)
    {
        int score = 0;
        int numAverage = 0;
        int magBase = GetCandidateOffset(wf, candidate);
        var mag = wf.Mag;

        // Sync symbols at relative blocks 1-4, 34-37, 67-70 and 100-103.
        for (int m = 0; m < 4; m++)
        {
            for (int k = 0; k < 4; k++)
            {
                int block = 1 + (33 * m) + k;
                int blockAbs = candidate.TimeOffset + block;
                if (blockAbs < 0) continue;
                if (blockAbs >= wf.NumBlocks) break;

                int p = magBase + (block * wf.BlockStride);
                int sm = Ft8Constants.kFT4_Costas[m][k];

                if (sm > 0)
                {
                    score += mag[p + sm] - mag[p + sm - 1];
                    numAverage++;
                }
                if (sm < 3)
                {
                    score += mag[p + sm] - mag[p + sm + 1];
                    numAverage++;
                }
                if (k > 0 && blockAbs > 0)
                {
                    score += mag[p + sm] - mag[p + sm - wf.BlockStride];
                    numAverage++;
                }
                if (k + 1 < 4 && blockAbs + 1 < wf.NumBlocks)
                {
                    score += mag[p + sm] - mag[p + sm + wf.BlockStride];
                    numAverage++;
                }
            }
        }

        return numAverage > 0 ? score / numAverage : 0;
    }

    private static void HeapifyDown(Ft8Candidate[] heap, int heapSize)
    {
        int current = 0;
        while (true)
        {
            int left = 2 * current + 1;
            int right = left + 1;
            int smallest = current;
            if (left < heapSize && heap[left].Score < heap[smallest].Score)
                smallest = left;
            if (right < heapSize && heap[right].Score < heap[smallest].Score)
                smallest = right;
            if (smallest == current)
                break;

            (heap[current], heap[smallest]) = (heap[smallest], heap[current]);
            current = smallest;
        }
    }

    private static void HeapifyUp(Ft8Candidate[] heap, int heapSize)
    {
        int current = heapSize - 1;
        while (current > 0)
        {
            int parent = (current - 1) / 2;
            if (!(heap[current].Score < heap[parent].Score))
                break;

            (heap[current], heap[parent]) = (heap[parent], heap[current]);
            current = parent;
        }
    }
}
