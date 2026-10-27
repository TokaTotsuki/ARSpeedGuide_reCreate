// ApiDataModels.cs
using System;
using System.Collections.Generic;
using Newtonsoft.Json;

// C#オブジェクトとしてJSONを扱うために[Serializable]属性が必要です。

// #################################################################
// ### Legacy API Models (旧API用のデータモデル) ###
// #################################################################

[Serializable]
public class Location
{
    public double lat;
    public double lng;
}

[Serializable]
public class Geometry
{
    public Location location;
}

[Serializable]
public class PlaceResult
{
    public string place_id;
    public string name;
    public Geometry geometry;
}

[Serializable]
public class PlaceSearchResponse
{
    public List<PlaceResult> results;
    public string status;
}

[Serializable]
public class Route
{
    public string overview_polyline;
}

[Serializable]
public class RouteResponse
{
    public List<Route> routes;
    public string status;
}

// #################################################################
// ### New API Models (新しいAPI用のデータモデル) ###
// #################################################################

// --- Places API (New) / searchText --- 

[Serializable]
public class NewPlaceSearchResponse
{
    public List<NewPlace> places;
}

[Serializable]
public class NewPlace
{
    public string id;
    public DisplayName displayName;
    public LatLng location;
}

[Serializable]
public class DisplayName
{
    public string text;
    public string languageCode;
}

[Serializable]
public class LatLng
{
    public double latitude;
    public double longitude;
    [JsonIgnore]
    public double altitude;
}

// --- Routes API / computeRoutes ---

[Serializable]
public class NewRouteResponse
{
    public List<NewRoute> routes;
}

[Serializable]
public class NewRoute
{
    public Polyline polyline;
    public int distanceMeters;
    public string duration;
}

[Serializable]
public class Polyline
{
    public string encodedPolyline;
}
