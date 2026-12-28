# Changelog

このファイルは `Flipbook Material Generator` の変更履歴を管理します。

## [1.2.0] - 2026-12-29

### Added

- **縦横比の維持と 1 コマ 512px**: 元動画・PNG 連番の縦横比を保った板（長辺 1）を標準化。上級設定から従来の正方形 1:1 や 1 コマ 512px／256px を選択可能（既存生成物は書き換えない）
- **圧縮最適化（DXT1 / BC7 / DXT5）**:
  - 不透明素材は DXT1（0.5 バイト/px）、透過素材および「画質優先」時は BC7（1 バイト/px、不可時は DXT5 へ代替）を適用
  - Texture2DArray も PC（Windows）ビルド時に圧縮し、非 PC ビルド先では無圧縮 RGBA32 で注意表示
  - スプライトシートの空きコマで不要にアルファ付き形式へ昇格しないよう制御
  - 複数ページ生成時は全フレームで 1 回だけ透過判定し、ページ間で形式を統一
- **GIF・透過 WebM（VP9 / VP8）対応**: 動画入力に `.gif` を追加し、透過 WebM は ffprobe の `codec_name` / `alpha_mode` に応じて `libvpx-vp9` / `libvpx` を自動切替。透過デコーダ不在時は不透明へ勝手に落とさず理由を表示して中止
- **表裏の目印（SEB-130）**: 生成 Prefab に `EditorOnly` タグ付きの `DirectionGuide`（表 `-Z` / 裏 `+Z`）を標準添付（Prefab 設定で OFF 可、ビルド時に自動除去）
- **NDMF 容量ビルドレポート（SEB-129）**: 任意依存の独立 asmdef（`Editor/NDMF/`）を追加し、アバター内の Flipbook 実テクスチャ合計が **30MB を超えた時だけ** NDMF Console へ枚数・形式・合計容量を通知（NDMF 未導入環境でもエラーなく動作）
- **コマ数上限の事前検証（SEB-83）**: 上限超過時は既存スロットを消さずに理由を出して中止（Texture2DArray は 256 枚固定、動画の端数 +1 枚のみ末尾を除外して続行）
- **計算ユーティリティ・テスト基盤**: `FlipbookLayout` / `FlipbookGeneratorUtility` / `FlipbookTextureMemoryScanner` の抽出および EditMode テスト一式を追加
- `package.json` に `"license": "MIT"` を追記

### Fixed

- **スロット上書きでシーン上の位置・大きさが初期化される問題を修正**: 上書き時に同名 Prefab（および Array アセット）を消さずに保存し直すことで GUID とシーン上の Transform を維持
- **4096 シートの取り込み縮小を修正**: `TextureImporter.maxTextureSize` をシートサイズに合わせて設定し、4096 のまま保持
- **シートの 2 の累乗レイアウト徹底**: コマサイズとグリッド行列を 2 の累乗にそろえ、ミップマップ有効時でも DXT1/BC7 圧縮が外れないように修正
- **PNG 連番の縦横比ずれを修正**: Unity の取り込み後サイズではなく `GetSourceTextureWidthAndHeight` で元解像度を取得
- **Linear 色空間での明るさ変化を防止**: `MakeReadable` の一時 RenderTexture を `RenderTextureReadWrite.sRGB` へ変更
- **容量見積りと表示を実形式に一致**: 固定の「PC/DXT5」表示を廃止し、実際の圧縮形式・ミップマップ・ページごとの実シートサイズに基づく見積りと生成後実測を表示
- **ドキュメントの Quad 法線記述を修正**: 実測に合わせて `-Z` へ訂正

### Changed

- 動画の抽出解像度が 1 コマの細かさより小さい場合、自動で 1 コマの細かさに引き上げるように変更
- FFmpeg フレーム抽出キャッシュ鍵に変換方式・デコーダ名を含め、旧版キャッシュとの衝突を防止

## [1.1.0] - 2026-04-07

### Fixed

- Texture2DArray / LilToon のフレーム上限が 64 にハードコードされていた問題を修正（最大シートサイズに応じた動的計算に統一）

### Changed

- フォルダ作成・テクスチャ読み込みの重複コードを FlipbookFileUtility に統合
- 未使用のデッドコード（TryAttachModularAvatar）を削除
- GUIStyle の毎フレーム生成を static キャッシュに変更
- プリセット（おすすめ / カスタム）を常時表示に変更し、Prefab 生成・自動分割もプリセット対象に追加
- FPS 計算機を折りたたみ化（デフォルト閉）
- Dry Run / Generate ダイアログの容量見積もりを RGBA32 から DXT5 表示に変更

### Added

- 実行セクションに推定テクスチャメモリー増加量をリアルタイム表示（PC/DXT5）
- Texture2DArray / LilToon モードに最大秒数ガイドを表示

## [1.0.0] - 2026-04-04

### Added

- 3 つの出力モードに対応（MultiPageSequence / Texture2DArray / LilToon）
- 動画ファイル入力に対応（FFmpeg 経由の PNG 抽出・音声抽出・トリミング）
- PNG 連番フォルダ入力に対応
- Prefab 生成・Modular Avatar 連携（MergeAnimator / ObjectToggle / Menu、リフレクション方式）
- AudioSource 対応（音声同期は MultiPageSequence のみ）
- Dry Run / Generate ワークフロー（結果ダイアログ表示）
- スロット方式の出力管理（自動番号付与、上書き、削除）
- 出力先 3 モード（元ソース直下 / ツール共通フォルダ / フォルダを指定）
- プリセット UI（おすすめ / カスタム）
- FPS 補助計算機（PNG 連番モード）
- FFmpeg 抽出キャッシュ（PNG / 音声）

### Changed

- UI を 5 セクション構成に整理（入力設定・出力設定・Prefab/MA 設定・実行・上級設定）
- HelpBox を警告・エラー専用に整理し、説明表示は miniLabel に変更
- ラベルをツール概念語は日本語、コンポーネント固有名は英語に統一
- 生成物の削除を File.Delete ベースに変更（ゴミ箱蓄積を防止）
- README / TOOL_INFO / package.json を公開向けに整備

### Notes

- MA は optional（未導入でも Prefab 生成は可能）
- lilToon は LilToon モード使用時のみ必要
- 動画入力には FFmpeg のインストールが必要

## [0.1.0] - 2026-03-28

### Added

- テンプレートから初期立ち上げ。repo 名・package id・namespace・menu path をツール固有の識別子に置換
- `package.json`、asmdef、README、各種メモを Flipbook Material Generator 用に更新
