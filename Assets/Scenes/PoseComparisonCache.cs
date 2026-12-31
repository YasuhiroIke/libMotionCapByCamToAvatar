using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

// Optional local PoseCompare/run.py results. No model or video is loaded here.
public sealed class PoseComparisonCache
{
    readonly string file;
    readonly IReadOnlyList<PoseSample> original;
    readonly List<PoseSample>[] cached = new List<PoseSample>[2];
    public bool Available => file != null;
    public int Source { get; private set; }
    public string Name => Source == 0 ? "Recorded" : Source == 1 ? "Lite" : "Full";
    public IReadOnlyList<PoseSample> Current => Source == 0 ? original : cached[Source-1];

    /// <summary>
    /// 元の録画に対応するモデル比較データの読み込みを準備する。
    /// <para>Locates optional model comparison data for the original recording.</para>
    /// </summary>
    public PoseComparisonCache(string folder,IReadOnlyList<PoseSample> samples)
    {
        original = samples;
#if UNITY_EDITOR
        string path = Path.Combine(Directory.GetParent(Application.dataPath).FullName,
            "PoseCompare",new DirectoryInfo(folder).Name+".jsonl");
        if (File.Exists(path)) file = path;
#endif
    }

    /// <summary>
    /// 比較元を切り替え、必要なモデルの解析結果を初回だけ読み込む。
    /// <para>Cycles the source and loads each model's saved results on first use.</para>
    /// </summary>
    public void Next()
    {
        if (!Available) return;
        int next = (Source+1)%3;
        if (next != 0 && cached[next-1] == null)
            cached[next-1] = Read(next == 1 ? "\"lite\"" : "\"full\"");
        Source = next;
    }

    // フレーム番号、時刻、点数を検証しながら指定モデルの結果を読み込む。
    // Reads one model's results while checking frame indices, timestamps and landmark counts.
    List<PoseSample> Read(string key)
    {
        var output = new List<PoseSample>(original.Count);
        foreach (string line in File.ReadLines(file))
        {
            var sample = JsonUtility.FromJson<PoseSample>(line);
            if (output.Count >= original.Count || sample.frame != output.Count ||
                sample.ms != original[output.Count].ms)
                throw new InvalidDataException("PoseCompare timestamps do not match this recording.");
            sample.width = original[output.Count].width;
            sample.height = original[output.Count].height;
            // JsonUtility cannot read nested arrays. Read only the flat numeric
            // rows of the requested model: image XY, world XYZ (Y up), visibility.
            int keyAt = line.IndexOf(key,StringComparison.Ordinal);
            int first = keyAt < 0 ? -1 : line.IndexOf('[',keyAt);
            if (first < 0) throw new InvalidDataException("Missing "+key);
            int end = first+1, depth = 1;
            for (; end<line.Length && depth>0; end++)
            {
                if (line[end]=='[') depth++;
                if (line[end]==']') depth--;
            }
            if (depth!=0) throw new InvalidDataException("Truncated "+key);
            string data = line.Substring(first+1,end-first-2).Trim();
            sample.detected = data.Length>0;
            if (sample.detected)
            {
                var numbers = data.Replace("[","").Replace("]","").Split(',');
                if (numbers.Length!=33*6) throw new InvalidDataException("Expected 33 landmarks.");
                sample.image = new Vector3[33];
                sample.world = new Vector3[33];
                sample.visibility = new float[33];
                for(int i=0;i<33;i++)
                {
                    float V(int j) => float.Parse(numbers[6*i+j],CultureInfo.InvariantCulture);
                    sample.image[i] = new Vector3(V(0),V(1),0);
                    sample.world[i] = new Vector3(V(2),V(3),V(4));
                    sample.visibility[i] = V(5);
                }
            }
            output.Add(sample);
        }
        if(output.Count!=original.Count) throw new InvalidDataException("Incomplete PoseCompare data.");
        return output;
    }
}
