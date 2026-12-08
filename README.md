# ARSpeedGuide_reCreate

[![Current Version](https://img.shields.io/badge/version-v0.8.0-blue.svg)](https://github.com/TokaTotsuki/ARSpeedGuide_reCreate)
[![Unity](https://img.shields.io/badge/Unity-2022.3.62f2-black.svg)](https://unity.com/)
[![ARCore](https://img.shields.io/badge/ARCore%20Extensions-1.51.0-green.svg)](https://developers.google.com/ar)

卒業研究：**ARペースメーカー・ナビゲーション**（Android / ARCore Geospatial API）。
指定した目的地までの歩行ルートをAR上に表示し、UFOのキャラクターが指定した速度・到着時刻に合わせて先導（ペースメイク）して歩いてくれるアプリです。

## 主な機能

- **Geospatial API による屋外AR（VPS）**: 経路上の各点を `ARGeospatialAnchor` / Terrain Anchor として配置
- **経路探索**: Google Directions / Places API による徒歩ルート取得
- **歩道スナップ**: PLATEAU 由来の歩道・横断歩道データ（JSON）へルートを吸着（`SidewalkSnapper_fromJSON`）
- **ペースメーカーキャラクター（ガイドUFO）**: 設定速度、または到着希望時刻から逆算した速度でルート上を浮遊・スピンしながら先導。追い越し・道路横断時の挙動にも対応
  - **光の尾（Trail）**: 移動速度に応じて幅と輝度が変化する速度連動エフェクト
  - **信号待ち演出**: 横断歩道手前で待機中、ホバリングしながら Ease In-Out（Sineカーブ）で緩急をつけて回転
  - **到着演出**: 目的地到達時にガイドUFOが上空のランドマークUFOへ加速しながら吸い込まれて消える
- **目的地ランドマーク（巨大UFO＋光の柱）**: 目的地上空35mに巨大UFOを配置し、地上へ光の柱（`ARBeaconPillar.shader` / `ZTest Always`）を照射。遠方でも視線上に投影して視認性を維持
- **建物・地形オクルージョン**: ARCore Streetscape Geometry＋深度マスクシェーダー（`DepthMaskOnly.shader`）により、UFOが現実の建物の裏に自然に隠れる表現を実現
- **高さ補正**: PLATEAU の標高データ・カメラ足元高さ・ベースアンカーのY固定／リベースによる上下ズレ抑制
- **近未来系ミニマルHUD & ロールピッカー**:
  - モード選択・設定速度・到着時刻（時・分）をすべてドラム式ロールピッカー（`RollPickerUI`）で操作
  - **モード連動テーマ**: 道案内モードはサイバーシアン、時間厳守モードはサイバーオレンジにUIアクセント・経路ライン色が一斉に連動
- **キャラクター照明**: カメラ追従ディレクショナルライト＋環境光の底上げで暗さを改善
- **走行ログ（CSV）**: VPS精度、アンカーロスト率、高さ、リベース回数などを記録し、端末の Downloads へ保存
- **デバッグ機能**: `DebugSpawnTowerInFront` でカメラ正面にテスト用ランドマークを強制表示

## 動作環境

| 項目 | 内容 |
|---|---|
| Unity | 2022.3.62f2 |
| レンダリング | URP 14 / Built-in（セットアップユーティリティが自動でシェーダー選択） |
| AR | AR Foundation 5.2.0 / ARCore XR Plugin 5.2.0 / ARCore Extensions 1.51.0 |
| 対象OS | Android（ARCore + Geospatial / Streetscape Geometry 対応端末） |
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
6. メニューから各アセット・UIを生成（**順番に実行**）
   - `Tools > Setup UFO Guide Character` : ガイドUFO（`UFO_Guide.prefab`）生成
   - `Tools > Setup Landmark UFO & Effects` : ランドマークUFO（`LandmarkUFO.prefab`）・光の尾・Streetscapeオクルージョン一括設定
   - `Tools > Apply Futuristic UI to Scene` : 近未来系HUD・全ロールピッカー（モード／速度／到着時刻）適用
7. シーンを保存し、`File > Build Settings` で Android を選択してビルド・実機へインストール

## 使い方

1. 屋外で端末を構え、VPS（Geospatial）が Tracking になるまで周囲をスキャン
2. 目的地を入力し、ナビゲートを開始
3. ロールピッカーで案内モード（道案内／時間厳守）と速度（または到着時刻）を選択して「移動開始」
4. 光の尾を引くガイドUFOを追いかけて歩く。横断手前ではUFOが待機回転し、目的地では上空の巨大UFOへ吸い込まれる
5. 終了時に走行ログ CSV が保存される

## ディレクトリ構成

```
Assets/
├── Scenes/              ARSpGuideSnapFromJson.unity（メインシーン）
├── Scripts/
│   ├── ARNavigationManager_snap.cs    ナビ全体の制御（ルート・UFO・到着演出・ログ・目的地）
│   ├── UFOFloatController.cs          UFO浮遊・回転・発光パルス・光の尾・信号待ち回転
│   ├── StreetscapeOcclusionRenderer.cs ARCore Streetscape Geometry 深度マスク描画
│   ├── SidewalkSnapper_fromJSON.cs    歩道データへのスナップ
│   ├── GoogleApiHelper.cs             Directions / Places API
│   ├── SidewalkData.cs, ApiDataModels.cs
│   ├── ScreenLogger.cs                画面上ログ表示（非アクティブ化で無効化可）
│   └── UI/
│       ├── FuturisticUITheme.cs       サイバーシアン／オレンジのカラー＆手続き型スプライト
│       ├── FuturisticHUDStyler.cs     HUDカード・モード連動テーマ・ロールピッカー統括
│       ├── FuturisticButtonFX.cs      リッチボタンの押下マイクロインタラクション
│       └── RollPickerUI.cs            ドラム式ロールピッカー（慣性回転・RectMask2D対応）
├── Editor/
│   ├── UFOWarpGateSetupUtility.cs     ガイドUFO自動生成
│   ├── LandmarkUFOSetupUtility.cs     ランドマークUFO・光の尾・オクルージョン一括設定
│   └── FuturisticUISetupUtility.cs    近未来系UI・初期レイアウト一括適用
├── Shaders/
│   ├── ARBeaconPillar.shader          光柱ビーコン（ZTest Always）
│   ├── DepthMaskOnly.shader           建物・地形オクルージョン用深度マスク
│   └── WarpGate.shader                ワープゲート用ポータルシェーダー
├── Models / Materials / Prefabs / Animations
└── StreamingAssets/     歩道・横断歩道 JSON（PLATEAU 由来）
```

## 主な Inspector 設定（`ARNavigationManager_snap`）

| 項目 | 説明 |
|---|---|
| `DestinationScale` | ランドマークUFOのスケール倍率（デフォルト: `3.0`） |
| `LandmarkAltitude` | ランドマークUFOの目的地地上からの高度（デフォルト: `35.0` m） |
| `ArrivalSuctionDuration` | 到着時にガイドUFOがランドマークへ吸い込まれる時間（デフォルト: `2.5` 秒） |
| `DestinationElevationOffset` | 地面への埋没防止用オフセット |
| `DebugSpawnTowerInFront` / `DebugTowerDistance` | ランドマークを正面に強制表示して外観確認 |
| `UseCharacterLight` / `CharacterLightIntensity` / `CharacterAmbientLevel` | キャラクター照明 |

## 走行ログ（CSV）

`fit_log_yyyyMMdd_HHmmss.csv` に毎フレーム周期で記録。主な列:
`hAcc_m`, `yAcc_deg`（VPS精度）, `anchors_lost`, `cam_y`, `ground_offset_y`, `rebase_count` など。

端末から取り出す例:

```powershell
adb pull /sdcard/Download/ ./pulled_logs
```

## バージョン履歴 (Changelog)

Gitコミット履歴に基づく主要なバージョンおよび機能追加・改善の記録です。

### v0.8.0 (2026-12) - 演出強化（巨大UFOランドマーク・光の尾・信号待ち・到着吸い込み・オクルージョン）＆ UIテーマ拡張
- **ランドマーク刷新（巨大UFO＋光の柱）**: 目的地上空35mに浮遊する `LandmarkUFO.prefab`（UFO本体・BeaconLight・高さ35m×幅3mの光柱）を追加（`LandmarkUFOSetupUtility`）
- **建物・地形オクルージョン**: ARCore Streetscape Geometry と深度専用シェーダー（`DepthMaskOnly.shader` / `StreetscapeOcclusionRenderer`）により、UFOが現実の建物の裏に自然に隠れるよう対応
- **歩行中演出（光の尾）**: ガイドUFOに `TrailRenderer` を追加し、移動速度に連動して幅と輝度が変化するエフェクトを実装（URP `Particles/Unlit` 加算）
- **信号待ち演出**: 横断歩道手前で停止中（`isWaiting`）にホバリングしながら Sine カーブ（Ease In-Out）で緩急をつけて回転
- **到着演出（吸い込み）**: 目的地到達時にガイドUFOが上空のランドマークUFOへ向かって加速しながら縮小し吸い込まれる `PlayArrivalSequence()` を実装
- **モード選択ロールピッカー & オレンジテーマ連動**: `ModeRollPicker` を追加し、時間厳守モード中はUIアクセントカラーと経路ライン（パーティクル）をサイバーオレンジへ一斉切替
- **ロールピッカー＆HUD修正**: フォント継承（`NotoSansJP-Medium SDF`）、連続スクロール補間、`RectMask2D` クリッピング、`StyleTextAsHudCard` のGraphic競合解消、調整済み初期レイアウトの永続化

### v0.7.0 (2026-11) - 近未来系UI（サイバー・ミニマルHUD）＆ ロールピッカー刷新
- **ロール式ピッカー**: 速度・到着時刻ドロップダウンを指で上下に回すドラム式ホイール（`RollPickerUI`）に刷新。既存の `TMP_Dropdown` ロジックと完全連動
- **リッチボタン**: 角丸シアン枠線＋半透明背景、押下時の微細スケール（0.95倍）＆発光マイクロインタラクション（`FuturisticButtonFX`）
- **HUDカード**: テキスト情報（`RouteInfoText`, `StatusText`）にシアンアクセントバー付き半透明ダークカードを付与し、屋外ARでの可読性を大幅向上
- **モード連動**: 道案内／時間厳守のモード切替に応じて、有効なピッカーをシアンで強調・無効側を自動減光
- **画面外ガイド＆ログ数値の無効化**: 画面上の目的地方向ガイド（矢印・角度）およびCSVログ記録（`dest_dist_m`, `dest_yaw_diff`, `dest_in_view`）をコメントアウト

### v0.6.0 (2026-11) - UFOガイドキャラクター & ワープゲートランドマーク
- **キャラクター刷新**: ガイドキャラクターを浮遊・スピン・パルス発光する「UFO (`UFO_Guide.prefab`)」に変更（`UFOFloatController`）
- **目的地ランドマーク刷新**: 目的地シンボルを三重回転リング＋渦巻きポータルの「ワープゲート (`WarpGate.prefab`)」に変更（`WarpGateController`）
- **ポータルShader実装**: `ARSpeedGuide/WarpGate.shader`（URP / Built-in RP両対応の渦巻きポータルエフェクト）
- **既存視認性機能の統合**: ワープゲート上空にも80m光柱ビーコン（`ZTest Always`）を併装し、遠方視認性を維持
- **セットアップユーティリティ**: ワンクリックで環境構築・外部FBX取り込みが可能な `UFOWarpGateSetupUtility` を追加

### v0.5.0 (2026-11) - 猫ナビゲーター & 巨大キャットタワー・視認性抜本改善
- **キャラクター刷新**: ナビゲーターを 3D「猫」モデルに変更（`CatSetupUtility` で Rig / Animator / テクスチャ自動生成）
- **キャラクター照明**: カメラ追従ディレクショナルライト（`CharacterLight`）および環境光底上げ（暗さ解消）
- **目的地キャットタワー（原寸10m）**: 目的地のシンボルを10mの巨大キャットタワーに変更
- **上空80mの光柱ビーコン**: `Custom/ARBeaconPillar` シェーダー（`ZTest Always` / 加算半透明）により、ビルやAR深度オクルージョンを貫通して空に光柱を表示
- **遠方表示 & 地面潜り込み防止**: 400m先などの遠方でも視線上に引き寄せて投影、地面（アスファルト）下への埋没を防ぐ高さクランプを追加
- **画面外方向ガイド**: カメラ画角外にある際、画面ステータスにリアルタイムで方向と角度差を表示（例: `🎯 目的地: 395m ➔ 右へ 42°`）
- **検証デバッグ機能**: `DebugSpawnTowerInFront` トグルにより、カメラ前方25mにテスト用タワーを強制表示可能に
- **テレメトリ追加**: 走行ログに `dest_dist_m`, `dest_yaw_diff`, `dest_in_view` カラムを追加

### v0.4.0 (2026-10) - PLATEAU 標高補正 & 走行ログテレメトリ強化
- **PLATEAU 相対標高補正**: ルート沿いの標高データとカメラ足元高さを統合し、高低差のある坂道での追従性を向上
- **ARCore ドリフト防止（50m リベース & ベースY固定）**: 移動開始時のベースアンカーY固定および 50m 移動ごとの自動リベースにより、長距離歩行時の上下浮き沈みを抑制
- **走行ログ自動保存**: 端末内部ストレージから Android `MediaStore.Downloads`（Downloadsフォルダ）へ移動完了時に自動コピー
- **ミリ秒タイムスタンプ**: `fit_log` CSV に `HH:mm:ss.fff` の実時間タイムスタンプを追加

### v0.3.0 (2026-08) - ペースメーカーUX・到着時刻逆算・道路横断制御
- **到着時刻指定ナビ**: 到着希望時刻（時・分 Dropdown）から必要な歩行速度をリアルタイム逆算
- **追い越し検知・ペース復帰**: ユーザーがキャラを追い越した際の一時的ブースト＆ワープ処理
- **道路横断制御**: 横断歩道区間の検出、横断中の全体進捗表示、ユーザーが1m以上遅れた際の一時停止機能
- **リルート安定化**: 経路逸脱時の自動再探索およびアンカー・キャラクターのクリーンアップ待機処理

### v0.2.0 (2026-07) - PLATEAU 歩道スナップ & 経路描画刷新
- **歩道データスナップ（`SidewalkSnapper_fromJSON`）**: Google Directions の道路中心線ルートを PLATEAU 歩道・横断歩道ネットワークへ吸着
- **均等ドット経路描画**: `LineRenderer` を廃止し、視野角に依存しない `ParticleSystem` ビルボード均等ドットへ移行（テクスチャ歪み・起動時アーティファクト解消）
- **EUN座標変換の安定化**: カメラ回転と `EunRotation` の合成による正確なワールド座標変換

### v0.1.0 (2026-06) - ARCore Geospatial 基盤・初期プロトタイプ
- **屋外AR基盤**: Google Cloud ARCore Geospatial API と Directions / Places API の連携
- **ルートアンカー配置**: 経路上に `ARGeospatialAnchor` を配置し、キャラクターの移動・向き制御を実装
- **APIキー管理**: `EditorPrefs` および Android 実機用 `PlayerPrefs` / Resources による API キー管理機能

## ライセンス・データ出典

- 歩道・横断歩道データ: [PLATEAU（国土交通省）](https://www.mlit.go.jp/plateau/)
- ライセンスは未設定（卒業研究用）
