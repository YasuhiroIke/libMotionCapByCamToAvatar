using UnityEngine;

namespace LibMotionCap
{
    public enum PoseModelVariant { Full, Lite }

    public static class PoseModel
    {
        /// <summary>
        /// Resources から Full モデルを読み込む。見つからない場合は FileNotFoundException を送出する。
        /// <para>Loads the Full model from Resources. Throws FileNotFoundException if the asset is missing.</para>
        /// </summary>
        public static TextAsset LoadFull() => Load(PoseModelVariant.Full);

        // 選択したモデルだけを読み込む。 / Load only the requested model asset.
        public static TextAsset Load(PoseModelVariant variant)
        {
            string path = variant switch
            {
                PoseModelVariant.Full => "libMotionCap/pose_landmarker_full",
                PoseModelVariant.Lite => "libMotionCap/pose_landmarker_lite",
                _ => throw new System.ArgumentOutOfRangeException(nameof(variant))
            };
            var model = Resources.Load<TextAsset>(path);
            if (model == null)
            {
                throw new System.IO.FileNotFoundException($"Pose model missing from Resources: {path}");
            }
            return model;
        }
    }
}
