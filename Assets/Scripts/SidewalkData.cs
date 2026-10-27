using System.Collections.Generic;

/// <summary>
/// 歩道データのJSON構造定義。緯度経度で保存する。
/// テスト用プロジェクトと道案内アプリの両方で使用する。
/// </summary>

[System.Serializable]
public class SidewalkDataRoot
{
    public string areaName;
    public string exportedAt;
    public List<SidewalkLine> sidewalks;
}

[System.Serializable]
public class SidewalkLine
{
    /// <summary>"sidewalk" = 歩道中心, "road_left" / "road_right" = 生活道路側端</summary>
    public string type;
    /// <summary>歩道や道路側端を構成する頂点リスト（緯度経度）</summary>
    public List<LatLngPoint> points;
}

[System.Serializable]
public class LatLngPoint
{
    public double latitude;
    public double longitude;
    public double altitude;

    public LatLngPoint() { }

    public LatLngPoint(double lat, double lng, double alt = 0.0)
    {
        latitude  = lat;
        longitude = lng;
        altitude  = alt;
    }
}
