# libMotionCapByCamToAvatar

[English](README.md) · **[はじめての PoseLab](docs/first-steps.ja.md)**

カメラ1台で人の動きを捉え、Unity の Humanoid アバターに反映する実験プロジェクトです。姿勢の検出に MediaPipe Pose を使います。デモは Web カメラと Unity Editor で試せます。

**PoseLab では自分の動きでアバターをリアルタイムに動かせます。** Standard、SD、SuperSD を切り替えたり、短く録画して同じコマを3体で見比べたりできます。

![標準体型とSD体型のアバターが並んで左右のパンチと前蹴りをする様子](docs/images/poselab.gif)

左が標準体型、右がSD体型です。1本の録画から同じ動きを再現し、開始時の体の向きに対して斜め45度から撮影しました。最後の0.4秒はループ用に最初の姿勢まで補間しています。

## まず動かしてみる

1. リポジトリをクローンし、Unity Hub からプロジェクトのルートを Unity **6000.0.80f1** で開きます。
2. [PoseLab.unity](Assets/Scenes/PoseLab.unity) を開いて Unity の再生ボタンを押し、カメラの使用を許可します。
3. **Tracking** が表示されたら右上の **Avatar: Off** を押します。両腕を下ろして少し静止し、動きながらアバターの正面と側面を確認します。
4. **Avatar: Standard** を押すと SD、さらに押すと SuperSD に切り替わります。録画は任意です。**Record** と **Stop recording** で保存すると、**Replay → Compare IK → Full Body** で比較できます。

[はじめての PoseLab](docs/first-steps.ja.md) では、カメラの準備から、腕を前に伸ばして奥行きを比較するところまで案内します。MediaPipe とモデルは同梱され、アバターはコードで生成されます。

「録画 A」「録画 B」などは開発時の個人録画を指します。元映像やフレームごとの姿勢データは公開していません。再生を試すには、PoseLab で自分の動きを録画してください。

横歩きは **Root: InPlace** を **Horizontal** に切り替え、**Foot Lock ON** で試してください。[図解付き操作ガイド](PoseLab_Guide.html) では、移動モードの違いを図で切り替えられます。クローンしたフォルダの HTML ファイルをブラウザで開いてください。

スマホ用の表示を試すには、Hierarchy の **Pose Lab** を選び、Inspector の **Layout → Mobile** を指定します。Game ビューを縦長・横長に切り替えても、正面と側面を同時に確認できます。

スマホで背面カメラが映ったら、録画前にライブ画面の **Settings → Next camera** でインカメラに切り替えられます。

### 自分のアバターに組み込む

[カメラから Humanoid を動かす例](Assets/libMotionCap/README.md#カメラから-humanoid-を動かす) は、`Assets/libMotionCap` を移植して使えます。有効な Humanoid Avatar を持つ Animator が必要です。既存の Animator Controller との併用は未検証です。ポーズだけ必要な場合は `MotionSolver` から `HumanPose` を取得できます。

カメラがなくても、Editor の再生を停止して **Tools → PoseLab → Check Motion API** を実行すると、合成座標でアバターへの適用と追跡の復帰を確認できます。

### スマホで試す

Android は **Android 10 以降・ARM64**、iPhone は **iOS 16 以降** が対象です。Android のアプリ ID は `jp.usapyonsoft.poselab` です。自分のアプリとして配布する際は自身の ID に変更してください。

### iPhone 実機の署名設定

iOS 16 以降の実機向けです。共有の `com.example.poselab` は仮の Bundle ID です。Mac で Unity から iOS ビルドを出力する前に、プロジェクト直下の `UserSettings/PoseLabSigning.json`（Git 対象外）を作り、次の例を自分の ID に置き換えてください。

```json
{
  "bundleId": "org.yourdomain.poselab",
  "teamId": "ABCDE12345"
}
```

[ビルド後処理](Assets/Editor/PoseLabIosSigning.cs) は生成した Xcode プロジェクトにだけ設定を反映します。`teamId` を指定すると自動署名を設定します。省略した場合は Xcode の **Signing & Capabilities** でチームを選びます。ファイルを作らず、Xcode で Bundle Identifier とチームの両方を設定することもできます。設定の変更・削除後は新しい出力先に再ビルドしてください。

## 何を試せる？

映像で手首が肩の近くに見えたとき、手は肩のそばにあるのか、カメラに向かって伸びているのか。PoseLab では、同じ動作を正面と側面から見て、画像座標だけで推定した場合と奥行きを補助に使った場合を比較できます。骨長や直前の動きも推定に使いますが、前後の取り違え、震え、足の滑りはまだ起こります。

| 場所 | 内容 |
| --- | --- |
| [Assets/libMotionCap](Assets/libMotionCap/README.md) | カメラ入力、モデルと推論先の切り替え、姿勢推定、補間、追跡状態通知、Humanoid への適用と外部依存物 |
| [Assets/Scenes](Assets/Scenes) | PoseLab のシーン、録画・再生、各補正を組み合わせる比較処理、アバター表示 |
| [膝を100°曲げたのに、なぜ3°になったのか](docs/lessons-learned.ja.md) | 合成データで膝の推定ミスを切り分けた実験と、奥行き・可視性から学んだこと |
| [設計方針](Assets/libMotionCap/DESIGN.md)・[課題台帳](ISSUES.md) | 実装の詳細、検証結果、残っている課題 |

ライブ推論は Android／iOS 実機で **Full／GPU**、Editor で **Full／CPU** から始まり、アバターは先読みなしで動きます。**Inference settings**（スマホでは **Settings → Inference settings**）で **Lite** を選び、**Apply** で切り替えます。録画再生時には補正方式を切り替えて比較できます。モバイルへの組み込みは[移植時の確認事項](Assets/libMotionCap/README.md)をご覧ください。

## スマホ実機での推論速度

2026年12月30日に PoseLab で測定した短時間の参考値です。Standard アバターを表示し、640×480 入力、30 fps 要求、回転方式 Pixels、録画なしで比較しました。推論時間は1入力あたりの処理時間、推論 FPS はカメラの取り込みや描画も行うアプリで実際に推論した毎秒の入力数です。

| 端末 | モデル | CPU 推論時間 | CPU 推論 FPS | GPU 推論時間 | GPU 推論 FPS |
|---|---|---:|---:|---:|---:|
| Xperia SO-41A | Full | 142 ms | 5.7 | 83 ms | 9.6 |
| Xperia SO-41A | Lite | 99 ms | 7.5 | 68 ms | 11.0 |
| iPhone SE（第2世代、iOS 18.6.2） | Full | 21～22 ms | 30 | 約14 ms | 約30 |

**Full GPU の初回と通常時の比較**

| 計測区間 | Xperia SO-41A | iPhone SE（第2世代） |
|---|---:|---:|
| 推論器の初期化＋初回推論 | 3,082 ms | 223 ms |
| 通常推論（1入力あたり） | 83 ms | 14 ms |

Xperia の初回値は Full のまま CPU から GPU に切り替えたときの約3秒です。同じ端末で GPU のまま Full から Lite に切り替えたときは、初期化と初回推論に 1,779 ms かかりました。

**iPhone SE の発熱について**　CPU 推論では短時間で本体がかなり熱く感じられました。約30秒の録画終盤には CPU 推論が 28.54 ms（27.46 fps）となり、録画停止後にも 32.53 ms の区間がありました。端末温度は測定しておらず、速度低下と発熱の因果関係は未確認です。

Full GPU での録画中は Xperia が約7.5 fps、iPhone SE が平均約29 fps でした。iPhone SE でも一時的に21.5 fps まで下がり、30 fps に戻りました。長時間の連続動作は未検証です。

## 録画とライセンス

Editor の録画は映像と姿勢データを含み、`PoseLabRecordings/` に保存されます。このフォルダと `PoseCompare/` は Git の対象外です。プロジェクトを ZIP などで共有するときも両方を除外してください。

Android で Downloads に書き出した ZIP にもカメラ映像が入ります。iOS 版では「ファイル」からアプリの Documents 全体を閲覧・編集できます。不具合の報告には、まず端末名・設定・再現手順を記載し、顔や室内が映る録画、署名設定、個人情報を含むログをそのまま添付しないでください。

libMotionCap と PoseLab の自作コード（アバター生成処理を含む）および付属の自作文書には [MIT ライセンス](LICENSE)を適用します。

外部の同梱物にはそれぞれの利用条件が適用されます。[MediaPipeUnityPlugin のライセンス](Assets/libMotionCap/ThirdParty/MediaPipe/LICENSE.md)、[第三者の権利表記](Assets/libMotionCap/ThirdParty/MediaPipe/Third%20Party%20Notices.md)、[Full・Lite の出典とライセンス](Assets/libMotionCap/ThirdParty/MediaPipe/MODELS.md)（Apache 2.0）、[MakeHuman の骨格比率の出典](Assets/libMotionCap/ThirdParty/MakeHuman/NOTICE.md)（CC0 1.0）をご確認ください。
