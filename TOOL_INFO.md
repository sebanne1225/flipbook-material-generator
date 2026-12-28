# TOOL_INFO

このファイルは、`Flipbook Material Generator` の repo 補助文書です。README の代わりではなく、公開準備や listing 反映時に確認したい情報を短くまとめています。

## 基本情報

- ツール名: `Flipbook Material Generator`
- package名: `com.sebanne.flipbook-material-generator`
- 表示名: `Flipbook Material Generator`
- Runtime asmdef: `Sebanne.FlipbookMaterialGenerator`
- Editor asmdef: `Sebanne.FlipbookMaterialGenerator.Editor`
- Optional NDMF asmdef: `Sebanne.FlipbookMaterialGenerator.Editor.NDMF`（`nadena.dev.ndmf` 導入時のみ有効）
- 現在 version: `1.2.0`

## 公開メタ情報

- GitHub repo: `https://github.com/sebanne1225/flipbook-material-generator`
- changelogUrl: `https://github.com/sebanne1225/flipbook-material-generator/blob/master/CHANGELOG.md`
- listing repo: `https://github.com/sebanne1225/sebanne-listing`
- 参考 listing page (`VCC` 追加先ではない): `https://sebanne1225.github.io/sebanne-listing/`
- VCC に追加する URL: `https://sebanne1225.github.io/sebanne-listing/index.json`
- listing 側に追加する `githubRepos`: `sebanne1225/flipbook-material-generator`

## 公開スコープの要約

- 動画ファイルまたは PNG 連番からスプライトシートとフリップブックマテリアルを生成する
- 3 つの出力モードに対応（MultiPageSequence / Texture2DArray / LilToon）
- Prefab 生成・MA 連携に対応（MA は optional、リフレクション方式）
- Dry Run で生成内容を事前確認できる
- 動画入力は FFmpeg 経由（MP4 / 透過 WebM (VP9/VP8) / GIF 等、FPS 指定、トリミング、音声抽出対応）
- 元縦横比の維持（標準）と正方形 1:1 選択、DXT1 / BC7 / DXT5 圧縮、EditorOnly の表裏目印、NDMF 容量ビルドレポート（30MB 超過時のみ）に対応

## 導入導線の前提

- 主導線は VCC / VPM
- Git URL / local package 導入は補助扱い
- MA / lilToon / NDMF は optional。未導入でも基本機能は動作する
- 動画入力には FFmpeg が PATH に必要（透過 WebM には `libvpx-vp9` / `libvpx` デコーダが必要）

## 既知の制限

- Texture2DArray は最大 256 フレーム、LilToon はシート収容上限あり（超過時はスロットを消さず生成を中止）
- Texture2DArray / LilToon では音声と映像の同期不可
- Texture2DArray の圧縮は PC（Windows）ビルド時のみ適用（非 PC ビルド先では無圧縮 RGBA32 で生成し注意表示）
- LilToon モードは lilToon シェーダーが必要
- lilToon プロパティ名はハードコード（バージョンアップ時に手動確認）
