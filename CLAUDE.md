## Goal

動画ファイルまたはPNG連番からスプライトシートとフリップブックマテリアルを生成する Unity Editor ツール。

## Current State

3モード（Texture2DArray / LilToon / MultiPageSequence）× 2入力モード（VideoFile / PngSequence）が動作。SpriteSheet モードは除外済み。version 1.2.0 実装済み（2 の累乗シートレイアウト、DXT1/BC7/DXT5 圧縮最適化、元縦横比維持・1コマ 512px、GIF・透過 WebM VP9/VP8 対応、EditorOnly 表裏目印 DirectionGuide、任意依存 NDMF 30MB 容量レポート、コマ数上限の事前検証、スロット上書き時のシーン位置維持）。

機能の全量仕様は正本を各所へ委譲 — ユーザー面（入力・出力管理・Prefab/MA・UI・上級設定）は `Documentation~/notes/guide-source/`、非自明な設計判断は `Documentation~/notes/technical/` + 本ファイル下部「技術知見（flipbook 固有）」節、各ファイルの役割は下部「ファイル構成」節、実挙動はコード直読が正本。後回しは knowledge-base `records/next-phase/tool-dev.md`「Flipbook」節。

## 技術知見（flipbook 固有）

### LilToon / Quad 法線
- Unity の `PrimitiveType.Quad` の表（法線）は **-Z 向き**（アバター正面 `+Z` の反対向き。実測確認済み）
- Quad 使用時は `_Cull=0`（両面描画）を維持しつつ、Prefab に `EditorOnly` の表裏目印 `DirectionGuide`（表 `-Z` / 裏 `+Z`）を標準添付して向きを判別できるようにする
- Main2nd DecalAnimation に必要なキーワード: `_COLORADDSUBDIFF_ON` + `_SUNDISK_NONE`
  → `material.EnableKeyword()` で設定（`SetFloat` だけでは不足）
- `Shader.Find("lilToon")` で可用性検出（リフレクションより簡潔）

### シートサイズ・レイアウト・圧縮（1.2.0）
- 計算は `FlipbookLayout` に集約。シートのコマ寸法と行列数は **必ず 2 の累乗** にそろえる（非 2 の累乗シート + ミップマップ有効で Unity が RGB24 無圧縮へ落ちる罠の回避）
- `FlipbookSheetBuilder` は `TextureImporter.maxTextureSize` をシートサイズに合わせて設定（4096 維持）し、不透明は `alphaSource=None` + DXT1、透過あり・画質優先は BC7（不可時 DXT5 代替）を Standalone オーバーライドで設定
- PNG 連番の縦横比は Unity 取り込み後サイズではなく `TextureImporter.GetSourceTextureWidthAndHeight` で元解像度から算出
- `FlipbookFileUtility.MakeReadable` は Linear 色空間での明るさ変化を防ぐため `RenderTextureReadWrite.sRGB` を使用
- Texture2DArray は PC（Windows）ビルド時のみ DXT1 / BC7（代替 DXT5）圧縮し、`CopySerialized` で上書き時 GUID を維持。非 PC ビルド先では無圧縮 RGBA32 で注意表示
- 透過 WebM は ffprobe の `codec_name` / `alpha_mode` に応じて `libvpx-vp9` / `libvpx` を使い分け、透過デコーダ不在時は不透明へ落とさず中止する。フレームキャッシュ鍵にも変換方式を含める
- NDMF 容量ビルドレポートは `Editor/NDMF/` の独立 asmdef（`defineConstraints: ["FLIPBOOK_HAS_NDMF"]`）で任意依存分離し、合計 30MB を超えた時のみ NDMF Console へ 1 カード通知する

### PNG Sequence FPS
- UI の FPS は元動画の FPS ではなく PNG 書き出し時の FPS を入力する
- FFmpeg 等で間引かれる場合があるため「枚数 ÷ 秒数」で確認

### MA ObjectToggle / Menu 配置
- ObjectToggle のターゲットは ObjectToggle より下の階層に置く（先祖オブジェクトは不可）
- AvatarObjectReference は referencePath に相対パス文字列を直接セット + targetObject（NonPublic）に GameObject を直接セット
  → Set(GameObject) を Prefab 保存前の一時オブジェクトに呼ぶとパス解決が壊れる
- MenuInstaller は root 直付けせず専用子オブジェクト（例: MA Menu/）に置く
  → MenuInstaller + SubMenu 型 MenuItem を同じオブジェクトにアタッチし、子の MenuItem を束ねる
- subMenuSource は Children に明示設定（デフォルト値に依存しない）

### FX レイヤーと表示制御
- MergeAnimator で FX 統合された AnimatorController はアバタールートの Animator で常時動作
- ObjectToggle でオフにしても FX 再生は止まらない
- 「オフ中に止めて途中から再開」は VRChat + MergeAnimator 環境では実現困難
- keepAnimatorStateOnDisable: MA なし・Animator 単体運用時にオブジェクトをオフにして途中から再開する手段として使える可能性があるが、VRChat 環境での動作は未検証・不安定の可能性あり
- FX 制御（EX メニュー等）と Animator 停止（keepAnimatorState）は構造的に排他。MergeAnimator で FX 統合すると Animator は常時動作し止められない

### writeDefaultValues 非依存設計
- 各 AnimationClip が「自分 ON・他全ページ OFF」を明示キーフレームで制御
- Audio m_IsActive も全ステート（Idle/Page1-N/ResetPage1）で明示キーフレームを持つ
- WD = true のままでも問題ない（暗黙のデフォルト復帰に頼っていない）
- 一部ステートだけで m_IsActive を操作すると WD=true の他ステートでデフォルト値に書き戻されるため、全ステートに明示キーフレームが必要

### 音声と映像の同期制約
- Texture2DArray / LilToon はシェーダーベースアニメーション（_Time 依存）で AnimatorController を使わないため、音声との再生同期は不可能
- Audio 用途はループ BGM・環境音など同期不要のものに限られる
- MultiPageSequence のみ Animator 制御なので Animation layer 連動で映像・音声の同期が可能

### テクスチャメモリー見積もり・計測
- `FlipbookGeneratorUtility.CalculateTextureBytes` / `CalculateActualTextureBytes` / `EstimateTextureBytes` に計算を一本化し、OnGUI / DryRun / Generate / NDMF レポートの全箇所で再利用する
- 実際の圧縮形式（DXT1: 0.5B/px、BC7・DXT5: 1B/px、RGBA32: 4B/px）、ミップマップ有無（シートあり・配列なし）、ページごとの実シートサイズをそのまま計算する

### Audio 制御: m_IsActive vs m_Enabled
- AudioSource.m_Enabled の OFF→ON では playOnAwake は発火しない（コンポーネント有効化のみ）
- GameObject.m_IsActive の OFF→ON で playOnAwake が発火し、再生が先頭から始まる
- MultiPageSequence の Audio 制御は m_IsActive を使用（全ステートで明示キーフレーム）

## Current Blocker

なし。

## Rules

- 非破壊を最優先にし、既存データや既存設定を直接書き換える前に確認手段を用意する。
- Dry Run優先で、まずは変更予定の内容を確認できる導線を用意する。
- Editor-only ファイルの namespace は `Sebanne.FlipbookMaterialGenerator.Editor` に統一する。

## 次フェーズ候補

knowledge-base `records/next-phase/tool-dev.md`「Flipbook」節（後回しの正本）を参照。旧 Notion 次フェーズ候補 DB は凍結。
