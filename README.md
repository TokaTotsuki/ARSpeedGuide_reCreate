# ARSpeedGuide_reCreate

卒業研究：**ARペースメーカー・ナビゲーション**（Android / ARCore Geospatial API）。
指定した目的地までの歩行ルートをAR上に表示し、猫のキャラクターが指定した速度・到着時刻に合わせて先導（ペースメイク）して歩いてくれるアプリです。

## 主な機能

- **Geospatial API による屋外AR（VPS）**: 経路上の各点を `ARGeospatialAnchor` / Terrain Anchor として配置
- **経路探索**: Google Directions / Places API による徒歩ルート取得
- **歩道スナップ**: PLATEAU 由来の歩道・横断歩道データ（JSON）へルートを吸着（`SidewalkSnapper_fromJSON`）
- **ペースメーカーキャラクター（猫）**: 設定速度、または到着希望時刻から逆算した速度でルート上を歩行。追い越し・道路横断時の挙動にも対応
- **高さ補正**: PLATEAU の標高データ・カメラ足元高さ・ベースアンカーのY固定／リベースによる上下ズレ抑制
- **目的地キャットタワー（高さ10m）**: 遠方でも見えるよう、視線上に投影して表示
  - 上空80mの**光柱ビーコン**（`ZTest Always`、遮蔽物越しでも視認可能）
  - 画面外のときは方向・距離をステータスに表示（例: `🎯 目的地: 395m ➔ 右へ 42°`）
- **キャラクター照明**: カメラ追従ディレクショナルライト＋環境光の底上げで暗さを改善
- **走行ログ（CSV）**: VPS精度、アンカーロスト率、高さ、リベース、目的地距離・方位差などを記録し、端末の Downloads へ保存
- **デバッグ機能**: `DebugSpawnTowerInFront` でカメラ正面にテスト用タワーを強制表示

## 動作環境

| 項目 | 内容 |
|---|---|
| Unity | 2022.3.62f2 |
| レンダリング | Built-in / URP 14（`CatSetupUtility` が自動でシェーダー選択） |
| AR | AR Foundation 5.2.0 / ARCore XR Plugin 5.2.0 / ARCore Extensions 1.51.0 |
| 対象OS | Android（ARCore + Geospatial 対応端末） |
| その他 | TextMeshPro, UniVRM (VRM1.0), FBX Exporter |

## セットアップ

1. リポジトリをクローンし、Unity Hub から Unity 2022.3.62f2 で開く
2. `Packages/manifest.json` の **ARCore Extensions** は `file:` 参照のローカルパスです。環境に合わせて書き換えてください
   （[arcore-unity-extensions](https://github.com/google-ar/arcore-unity-extensions) 1.51.0 の tgz）
3. Google Cloud で以下を有効化し、API キーを取得
   - ARCore API（Geospatial / Streetscape）
   - Directions API / Places API
4. `GoogleApiHelper`（Inspector）に API キーを設定
   ※ APIキーは**リポジトリにコミットしないでください**
5. シーン `Assets/Scenes/ARSpGuideSnapFromJson.unity` を開く
6. メニューから各アセットを生成
   - `Tools > Setup Cat Character` : 猫キャラクター（Prefab / Animator）
   - `Tools > Setup Cat Tower Destination` : 目的地キャットタワー（高さ10m＋光柱）
7. `File > Build Settings` で Android を選択してビルド・実機へインストール

## 使い方

1. 屋外で端末を構え、VPS（Geospatial）が Tracking になるまで周囲をスキャン
2. 目的地を入力し、ナビゲートを開始
3. 速度（または到着時刻）を選択して「移動開始」
4. 猫を追いかけて歩く。画面のステータスで VPS 精度・高さ・目的地までの距離/方向を確認
5. 終了時に走行ログ CSV が保存される

## ディレクトリ構成

```
Assets/
├── Scenes/              ARSpGuideSnapFromJson.unity（メインシーン）
├── Scripts/
│   ├── ARNavigationManager_snap.cs   ナビ全体の制御（ルート・キャラ・ログ・目的地）
│   ├── SidewalkSnapper_fromJSON.cs   歩道データへのスナップ
│   ├── GoogleApiHelper.cs            Directions / Places API
│   ├── SidewalkData.cs, ApiDataModels.cs
│   └── ScreenLogger.cs               画面上ログ表示
├── Editor/              CatSetupUtility（猫・タワー自動生成）ほか
├── Shaders/             ARBeaconPillar.shader（光柱）
├── Models / Materials / Prefabs / Animations
└── StreamingAssets/     歩道・横断歩道 JSON（PLATEAU 由来）
```

## 主な Inspector 設定（`ARNavigationManager_snap`）

| 項目 | 説明 |
|---|---|
| `DestinationScale` | 目的地タワーの倍率（Prefab原寸が10mなので 1.0 で10m） |
| `DestinationElevationOffset` | タワーの浮上オフセット（地面への埋没防止） |
| `DebugSpawnTowerInFront` / `DebugTowerDistance` | タワーを正面に強制表示して外観確認 |
| `UseCharacterLight` / `CharacterLightIntensity` / `CharacterAmbientLevel` | キャラクター照明 |
| `ShowDestinationGuidance` | 目的地方向ガイドの表示 |

## 走行ログ（CSV）

`fit_log_yyyyMMdd_HHmmss.csv` に毎フレーム周期で記録。主な列:
`hAcc_m`, `yAcc_deg`（VPS精度）, `anchors_lost`, `cam_y`, `ground_offset_y`, `rebase_count`, `dest_dist_m`, `dest_yaw_diff`, `dest_in_view` など。

端末から取り出す例:

```powershell
adb pull /sdcard/Download/ ./pulled_logs
```

## ライセンス・データ出典

- 歩道・横断歩道データ: [PLATEAU（国土交通省）](https://www.mlit.go.jp/plateau/)
- ライセンスは未設定（卒業研究用）
