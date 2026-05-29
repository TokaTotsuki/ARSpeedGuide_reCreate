using System.Collections.Generic;

/// <summary>
/// 歩道データのJSON構造定義。
/// テスト用プロジェクトと道案内アプリの両方で使用する。
/// Assets/Scripts/ に置く。
/// </summary>

[System.Serializable]
public class SidewalkDataRoot
{
    /// <summary>エクスポート時のエリア名（任意）</summary>
    public string areaName;

    /// <summary>エクスポート日時</summary>
    public string exportedAt;

    /// <summary>基準座標（PLATEAUのオフセット値）</summary>
    public SerializableVector3 originOffset;

    /// <summary>歩道ラインのリスト（InsideWayのみ）</summary>
    public List<SidewalkLine> sidewalks;
}

[System.Serializable]
public class SidewalkLine
{
    /// <summary>このWayを構成する頂点リスト（Unity座標系）</summary>
    public List<SerializableVector3> points;
}

[System.Serializable]
public class SerializableVector3
{
    public float x, y, z;

    public SerializableVector3() { }

    public SerializableVector3(UnityEngine.Vector3 v)
    {
        x = v.x; y = v.y; z = v.z;
    }

    public UnityEngine.Vector3 ToVector3()
    {
        return new UnityEngine.Vector3(x, y, z);
    }
}
