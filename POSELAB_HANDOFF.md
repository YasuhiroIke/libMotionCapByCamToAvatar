# PoseLab / libMotionCap 引き継ぎ

## 現行版の入口（2026-12-31）

初めて試す場合は [操作手順](docs/first-steps.ja.md)、組み込みには [ライブラリの使用例](Assets/libMotionCap/README.md)、公開準備には [課題台帳](ISSUES.md) を参照。以下の記録には検証当時の仕様や不採用の案も含まれる。「録画 A」「録画 B」などは開発用の個人録画。元映像、フレームごとの姿勢データ、`PoseCompare/` のローカル解析ファイルは公開していない。

- ライブは `CameraFrames` → `PoseSession` → `MotionSolver` → `HumanoidDriver` の順に処理する。録画再生も `LimbPipeline` と `BodyLandmarks` を共有する。
- プレビューは Standard、SD、SuperSD。Editor の **Tools → PoseLab → Check Motion API** で録画なしの動作確認ができる。
- Android のビルドと基本動作、Mac のクリーン clone、ビルド、アバター駆動、録画を確認済み。実機ごとの測定値には旧版の結果も含まれる。

## 2026-12-31 iPhone で撮影した別録画での TorsoX 検証

Windows の分離 Unity で iPhone の Full 録画4本（計2,458フレーム）を PoseReplay に読み込み、全 JPEG をデコードした。保存された推定結果を使用し、再推論はしていない。Standard、Filtered、MakeHuman、Rest、Stance ON、XY＋Z、Smooth ON、先読み・補間・Foot Lock OFF。アバターの計算と移動量を確認し、描画の自然さは未評価。録画時の iPhone 上で TorsoX を動かした試験は未実施。

- 約30秒の CPU 録画では、検出770入力中346入力で片方以上の足首座標が画面外。TorsoX は #103、Horizontal は #128 で原点を取得。両足首座標が画面外の #705～751 でも、取得済みの原点は両方式とも維持された。
- 同じ #705 から生の保存座標で両推定器を初期状態から動かすと、TorsoX は #719（502 ms 後）、従来の HipMotion は #804（3,581 ms 後）で原点を取得。通常のシークでは履歴が残るため、この比較では推定器を作り直した。
- 約30秒の GPU 録画では横移動が大きい #300～375 を含め、両方式で原点取得済みの815入力の X 変位の相関は約0.99。振幅や原点は異なる。残る2本は推定した両腰が画面外で両方式とも開始せず。画面外の判定は保存座標に基づき、実際の関節位置や移動距離の正解は未取得。

## 2026-12-31 下半身の見切れとルート移動

**試す手順**　ライブまたは再生のアバターで Root を Full の次の **TorsoX** に切り替える。顔・肩・腰を映し、腰の下に画面高の15%以上を残して約0.5秒直立する。距離を保って横へ一歩。まず Foot Lock OFF で Horizontal と比較する。開始時の胴長で縮尺を固定するため、前後移動は対象外。既定は InPlace のまま。

ローカルの録画3本を約10 Hz に間引き、上端と左右を固定し、下端だけを録画ごとに一定の高さで切った。各条件で Full／Lite の VIDEO 推論を独立に実行。各入力の画像座標を分離した Unity で HipMotion と TorsoMotion に渡した。各条件2,694入力。静止区間や動作により実際に隠れる部位は変わる。

|画面下端の目安|検出あり|従来の原点取得済み|TorsoX 原点取得済み|
|---|---:|---:|---:|
|元の画角|2,689|2,659|2,629|
|足首より上|2,685|502|2,618|
|膝より上|2,617|0|2,356|
|腰より上|2,399|0|0|

原点取得済みは検出があり Ready が true の入力数。短い欠損中の値の保持を含み、姿勢や移動の正解率を表さない。全身版とクロップ版で両方の TorsoX が有効な入力の左右変位差（絶対値の95%点）は足首条件で身長の3.51%、膝で6.01%。原点を取る時刻も異なり得る。同じ録画でしきい値を調整したため、別録画での検証が必要。

### 比較実験（本体には未採用）

- MC-057　鼻・肩・腰の5点で SQPnP、回転固定の並進推定、胴長だけの距離推定を比較。元の画角の垂直50度を仮定し、切り取り前の主点を使用。World を胴長で正規化。全身版と足首条件の奥行き差から各録画・モデルごとの中央値を除いた絶対値の95%点は順に身長の11.27%、12.84%、7.15%。クロップに対する一貫性の比較で、実距離の正解は不明。Prism の RANSAC と同一の実装ではない。
- MC-058　前腕方向を揃えてから手首・人差し指・小指で求めた回旋を比較。足首条件の全身版との差の95%点は Full 33°、Lite 55°。肘から先の4点の Visibility > 0.9 と手の幾何条件で絞ると約19°／13°だが、残るのは約29%／18%。膝条件で踵からつま先への水平角は全身版と95%点で約151°／140°ずれた。画面外の足の向きを常時使うのは避ける。
- MC-059　±3°の一様ノイズを与えた合成腕角度で予備比較。10 Hz、静止／毎秒45°／振幅45°・1 Hz の往復での角度 RMSE は現行 1.08°／2.08°／2.21°。角度をラジアンで処理した One Euro（最低・微分カットオフ各1 Hz、β=4）は 1.03°／1.99°／3.37°。β=10 では 1.21°／1.69°／1.94°。係数次第で利点が入れ替わる。実動作の優劣は未確定。

実験用スクリプトと数値データは作業 PC の `PoseCompare/CropLab/` に保管し、録画とともに Git 対象外。

## 2026-12-30 Mac での初回起動と iOS 実機検証

Windows で別フォルダへの clone とシーン・モデル・ネイティブライブラリの取得を確認。Mac 側では iOS 16.0 以上を対象に出力し、iPhone SE（第2世代）で Full CPU／GPU の動作を確認した。詳細は[実測値](README.ja.md#スマホ実機での推論速度)を参照。ローカル署名設定の導入後に新規出力したプロジェクトでの実機確認は MC-055 に残っている。以下の古い実験メモに出てくる個人録画や解析環境は初回起動には不要。

### プロジェクトの目的と実装の境界

単眼カメラの姿勢推定から、体格の異なる Unity Humanoid に使える関節の動きを取り出す。ライブでは未来のフレームを待たない。奥行きは補助情報として扱い、Visibility と座標の信頼度を分ける。精度の確認には正面と側面の両方を使う。

- [libMotionCap](Assets/libMotionCap/README.md) が再利用対象。カメラ設定と推論設定、動的切り替え、任意の CPU 再試行、姿勢推定と Humanoid への適用を含む。MediaPipe とモデルは同梱済み。
- [PoseLab](Assets/Scenes/PoseLab.cs) は設定 UI、切り替え結果の表示、比較モード、テスト用アバターの生成と描画、録画・再生、性能ログを受け持つ。[課題台帳](ISSUES.md) の MC-049～051 は対応済み。
- PoseLab の初期値は Android／iOS 実機で Full／GPU、Editor で Full／CPU。スマホの **Settings → Inference settings** で Full／Lite と CPU／GPU を選び、**Apply** でまとめて変更する。**Camera settings** は要求解像度・要求 FPS・回転方式・ミラー。録画やタイマーを止めてから変更する。新しいメニュー配置は Android の下記計測後に変更したため、実機での操作も確認する。

### Mac 側で最初に行うこと

1. 初回はリポジトリへのアクセス権があるアカウントで取得する。すでに clone 済みなら、作業中の変更を確認してから `git pull --ff-only` で更新する。

   ```sh
   git clone https://github.com/YasuhiroIke/libMotionCapByCamToAvatar.git
   cd libMotionCapByCamToAvatar
   git status -sb
   git log -1 --oneline
   ```

2. Unity **6000.0.80f1** と iOS Build Support、Xcode を用意する。Unity Hub でプロジェクトのルートを開く。まず Editor のコンパイルを確認し、失敗したら最初のエラーと発生段階を記録する。
3. `Assets/Scenes/PoseLab.unity` を開き Play。カメラを許可し、Full CPU で全身を映す。**Avatar → Standard** で直立、片腕を前に伸ばす動作、横一歩を正面・側面から見る。FPS 表示下の **Inference settings** で Lite に切り替える。Editor では CPU のみ。短い録画を作り、停止後に再生できることも確認する。
4. カメラが開かない場合は macOS のカメラ権限と入力デバイスを確認する。`DllNotFoundException` 等なら `Assets/libMotionCap/ThirdParty/MediaPipe/Runtime/Plugins/libmediapipe_c.dylib` の存在、Plugin Inspector の Editor 対象、Mac と Editor の実行アーキテクチャ、Console のロードエラー全文を確認する。

### iPhone 実機での順序

1. Unity の Build Profiles で iOS に切り替え、PoseLab シーンが有効なことを確認する。出力先の例は Git 対象外の `Builds/iOS/`。同梱の `MediaPipeUnity.framework` は実機用 ARM64。共有の `com.example.poselab` は仮の ID。既存の実機テストを継続する場合は、以前の Xcode プロジェクトの Bundle Identifier と署名チームを確認し、[README の手順](README.ja.md#iphone-実機の署名設定)で Mac の `UserSettings/PoseLabSigning.json` に設定してから再出力する。まずは iPhone SE（第2世代）を候補にする。
2. [ビルド後処理](Assets/Editor/PoseLabIosCameraUsage.cs) が生成した `Info.plist` で `NSCameraUsageDescription` の文言、`UIFileSharingEnabled` と `LSSupportsOpeningDocumentsInPlace` がともに YES か確認する。共有対象は Documents 全体。初回起動時の権限要求と許可後の映像を確認する。
3. 縦持ち・Standard・640×480 要求・30 fps 要求・Pixels・録画なしで **Full CPU → Full GPU → Lite GPU → Lite CPU** の順に各20～30秒測る。切替直後の初期化時間は別に残す。Xcode コンソールで `PoseLab: Perf` を検索し、通常の約2秒区間を使う。GPU で失敗したら警告と CPU 復帰後の動作も記録する。
4. Full GPU で録画前15秒 → 録画30秒 → 停止後15秒を比較する。**Clips → Replay** で映像と骨格の向き・同期を確認。「ファイル」→「この iPhone 内」→ PoseLab → `PoseLabRecordings` から日時フォルダを Mac の `PoseLabRecordings/` 直下にコピーし、Editor でも再生する。
5. 縦横持ち替え、前後カメラ、ミラー、Pixels／Points、バックグラウンド復帰を個別に試す。Points は画像回転を省いて推論後に座標を回す実験機能。速度に加えて、人物の捕捉や左右・姿勢の崩れも見る。余裕があれば10～30分連続使用し、発熱や FPS の変化を確認する。

### Android 比較値（Xperia SO-41A、2026-12-30）

縦持ち、Standard、640×480、30 fps 要求、Pixels、録画なし。短時間の観測値で、機種や OS 全体の性能を示すものではない。

| モデル | 推論先 | 推論 FPS | 推論 ms/入力 | カメラ ms/入力 |
|---|---|---:|---:|---:|
| Full | CPU | 5.7 | 142 | 28 |
| Lite | CPU | 7.5 | 99 | 30 |
| Full | GPU | 9.6 | 83 | 15 |
| Lite | GPU | 11.0 | 68 | 17 |

- 初期化と初回推論の合計は Full CPU → Full GPU で 3,082 ms、Full GPU → Lite GPU で 1,779 ms。切替中の一時停止と継続時の処理速度を分けて評価する。
- Lite GPU で Pixels → Points は回転処理 3.17 → 0.66 ms、推論 FPS 11.26 → 11.64。480×640 要求でも入力は 640×480。320×240 は反映されたが、別の比較区間で 11.94 → 12.62 fps。要求 FPS の Auto／60 でも大差は見られなかった。カメラの実 FPS は未計測。
- Full GPU の録画前／中／後は **9.49／7.49／9.50 fps**。30秒で225フレーム。録画処理 22.63 ms/入力のうち JPEG 圧縮が 20.69 ms、書き込みが 0.33 ms。推論は約84～85 ms で安定。姿勢データだけの保存や圧縮の別スレッド化は今後の検討案。

### 結果の残し方と Git

- `PoseLab: Perf` の `FPS` は推論入力の処理頻度。`Request` と `Input`、`RequestedDelegate` と `Delegate` をそれぞれ見比べる。`Delegate` は起動した推論器の設定を示し、全演算が GPU で動いたかまでは判定できない。詳細は[はじめての PoseLab](docs/first-steps.ja.md) と[操作ガイド](PoseLab_Guide.html)を参照。
- Mac の機種・CPU、macOS、Unity、Xcode、iPhone 機種・iOS、コミット、再現手順、測定条件と結果を残す。向きと画質は MC-045、実機性能は MC-048 に追記し、未確認の機種や条件は明記する。新しい不具合は台帳に登録し、解決時は日時も記入する。
- 検証時は非公開リポジトリの `main` を Windows と Mac で共有。変更前後に `git status` と差分を確認し、意図したファイルだけをコミットする。Unity の新規アセットは対応する `.meta` も含める。個人録画、`PoseLabRecordings/`、`PoseCompare/`、生成した Xcode プロジェクト、署名情報は共有しない。公開範囲の変更や履歴の書き換えは今回の検証に含めない。

## 2026-12-29 ライブアバターと腰の移動

- カメラ画面右上の Avatar で Standard／SD／SuperSD を選ぶ。Full、Filtered、MakeHuman、Rest、Stance、XY + Z、左右補正・手の重なり対策・画面外補正あり。未来の入力を待たず、直近2入力で Blend を行う。骨格表示用の Preprocess Camera は別系統。
- アバター表示中も Record または Record 30 s / 5 s delay で録画できる。録画開始後に直立区間を含める。録画前の履歴とアバターの描画は保存しない。
- Root はライブと再生で共通。横歩きは Horizontal と Foot Lock ON で確認する。Foot Lock の初期値はライブ ON、Desktop 再生 OFF。Mobile 再生はライブの設定を引き継ぐ。移動の原点と Neutral は別に取得する。[操作ガイド](PoseLab_Guide.html)に切り替え図と再生条件を掲載。
- Filtered の左右補正には耳と胴体からの横向き判定を導入済み。前後移動の追加補正と IK の奥行き候補の選択は実験段階。[課題台帳](ISSUES.md)の MC-035・036 を参照。

## 2026-12-28 先読みなしの再生

Compare IK 上段の Lookahead を OFF にすると、Filtered の次の入力による異常判定と補正、区間全体からの骨長推定、アバターと接地の先読み補間を止める。Estimated は逐次推定に切り替わるので開始直後に推定待ちがあり得る。再生用に一括計算はするが、その時刻より後の観測を各出力には使わない。現在はライブアバターでも同じ逐次処理を使う。

Avatar 表示時の Blend は Fast → Soft → Off。Fast は最大75ms、Soft は最大110ms かけて直前から最新の姿勢に追いつく。Off は即時に更新して次の入力まで保持する。Smooth は独立。Lookahead を ON（初期値）に戻すと従来の Interp が使える。

集計コード（ローカル `PoseCompare/IKNext/HumanPose/Lookahead/compare.py`） の出力列はモデル、入力 FPS、方式、連続3時点の件数、左右手首位置の二階差分ノルムの平均と95パーセンタイル、1ステップ移動量の95パーセンタイル（mm）、B のパンチ付近の基準コマ・ピーク時刻（ms）・手首の前方位置（mm）。hold は即時、ahead は先読みあり。録画 A～C、標準体型、Filtered、MakeHuman、Rest、Stance、XY+Z、50°/+10°、Smooth・Foot Lock・Offscreen・左右補正あり。50ms 刻みの結果で、真の動作に対する精度や実機の遅延は示さない。

[画像付き操作ガイド](PoseLab_Guide.html) は単体でブラウザから開ける。再生画面の L/R は全モードで初期 ON。ON は判定中、Upper・Lower・Both はそのコマで入れ替えた部位。従来の Original や Split の未補正条件を再現するには OFF を選ぶ。スクリプトから直接 LimbComparison を生成し correctSides を省略した場合は従来のモード別設定を使う。

## 2026-12-28 足滑りの検証

録画再生の Full Body で Avatar を Standard または SD にすると、画面上部の Foot Lock（初期 OFF）で比較できる。Stance は主に両脚で立つときの膝の曲がりを補正する。Foot Lock は HumanPose 転送後、画像上で止まった足を左右別々に判定し、腰の水平移動と股関節の向きで足首の滑りを抑える。膝角は維持する。足裏の回転やつま先の滑り、実空間での歩行距離は扱わない。録画 B の #1330～1460 はパンチ、#1761 は蹴り足の解除、#1677 は Full 5 FPS の入力間隔が長くなる例。

### 次に録画を足すなら

同じ場所で30秒ほど、頭と両足が入る固定カメラで撮る。初めと終わりに数秒静止し、次の順にゆっくり動く。動きの速さや回数は自由。

1. 両足を置いたまま左右に重心を移す。上体だけ動いても両足が止まるかを見る。
2. 左右に一歩ずつ移動して戻る。踏み出した足がすぐ離れ、着地後にまた止まるかを見る。
3. 左右交互に軽く膝を上げる。軸足と上げた足を取り違えないかを見る。
4. 余裕があれば、つま先を残してかかとを上げる。足首の位置だけでは判定が難しい例になる。

最初の追加録画は現行設定のまま評価してから調整する。同じ映像の Lite・Full、間引き、体型違いは別の被験者や新しい撮影条件を増やしたことにはならない。

## 2026-12-28 HumanPose の比較

アバター表示時の Smooth ON / OFF（初期 ON）は HumanPose 変換直前の骨の向きに作用する。原画・棒人間・下段の IK 数値はそのまま。Rig 数値は平滑化を含む転送結果。#246～270 の直立と #1357・#1423 前後のパンチで比較できる。

Editor の Play モードで Replay → Compare IK に入り、右下の All frames を押すと 30 → 15 → 10 → 5 FPS → All frames と切り替わる。設定変更時は一時停止する。Play で再開。記録時刻で区切った各区間の最初の姿勢を採用する。左上の Pose 番号と下段の動画フレーム番号の差で確認できる。元映像の再生速度は変わらない。実機での推論処理時間や入力の不規則な遅延は含まない。

Interp ON（初期値）はアバターのローカル回転を再生時刻で球面補間する。OFF で次の入力まで姿勢を保持する。検出抜け、追跡の切れ目、230 ms 超の間隔では補間しない。棒人間と IK 角度は元の入力を保持し、Rig は補間後。停止中は停止した時刻、コマ送りでは動画フレームの時刻を使う。録画では次の姿勢を先読みできる。ライブで同じ方式を使うには次の入力を待つためのバッファが必要。間引きで消えたパンチのピークは復元できない。

Replay → Compare IK → Full Body の右上で Avatar を Off → Standard → SD と切り替える。Hide video で原画を隠せる。左が水色、右が橙色の関節。下段の IK は転送前、Rig は転送後の関節角。動画に重ねる線の表示は Overlay / Raw only / IK only で変更する。アバターには XY または XY + Z で選んだ推定姿勢を渡す。四肢が揃わないフレームは表示を休止する。

録画 B の #256、#1357、#1423 で Bones を変更すると、表示モデルの骨長を固定したまま推定結果を比較できる。測定条件・画像（ローカル `PoseCompare/IKNext/HumanPose/README.md`） も参照。

進捗は [課題管理台帳](ISSUES.md) に集約。作業前に確認し、新しい課題や再発を登録する。確認条件を満たしたら解決日時（JST）と検証記録を追記する。

## 2026-12-28 履歴とカメラ設定

Replay → Compare IK → FullBody で、右上の SIDE を押す。下部の Perspective と Offscreen は独立して切り替えられる。Vertical FOV と Elevation は度数で指定し、Apply lens で反映する。仰角は見上げが正。Done で関節表示に戻る。関節名の * は画面外の制約を使った印。初期状態は両方 OFF。従来の Rays だけは OFF でも固定焦点を使う。50° と +10° は録画 B の比較用仮説で、実測値は未取得。

PoseCamera の投影は肩・股関節をそれぞれ起点とする局所モデル。体幹の深度は引き続き World を使う。正面・側面の両レイヤーを水平基準へ回転し、映像への重ね描きはカメラ座標で行う。Neutral 取得時は仰角の二重補正を避ける。設定の適用範囲は PoseLab の録画比較。元録画には書き込まない。

## 2026-12-28 可視性と信頼度の分離

Compare IK の手首表示は Vis（可視性）、Pres（画面内の存在）、Reliability（XY 観測の重み）。旧録画や既存の再推論結果の Pres は不明。Visibility の高さで本人確認はできない。低い場合にも座標に意味がある。Filtered の Hand overlap は重なり対策のみを切り替える。[設計](Assets/libMotionCap/DESIGN.md) と 比較結果（ローカル `PoseCompare/IKNext/Reliability/README.md`） を参照。

### 引き続き検討すること

- 追跡が切れた際の履歴破棄を実装済み。同じ位置での人物交代、影から本人への復帰判定は引き続き検討する。
- B #1360、#1423 の水平パンチでは、拳が切れていても手首が画面内と推定される場合がある。再入場と左右の混同を区別する方法、奥行きの選び方を検討する。
- B #246 の自動直立基準と、実際の前屈や背中に手を回す動作を区別して評価する。姿勢の制約は用途に応じて選べるようにする。
- 低頻度の入力では異常検出をすり抜けることがある。端末上の推論間隔と補間の遅延は録画の間引きと区別する。

## 録画 B の側面表示

Lite、MakeHuman、Balance、Stance ON、XY + Z、All frames で #246 を再生。正面図上部の Neutral を Off → Rest → Pitch で比較する。Rest は前傾基準と静止時の腕補正、Pitch は前傾基準のみ。自動取得できない動画は補正しない。側面の検証記録（ローカル `PoseCompare/IKNext/Side/README.md`） を参照。

## MakeHuman の骨長比率

Compare IK の Bones ボタンで Estimated / MakeHuman を切り替える。B の #218 と #1360 を Lite・Balance・Stance OFF で比較。直立で肘と膝が伸びる一方、パンチで肘が曲がりすぎるケースがあるため実験用とした。[出典とライセンス](Assets/libMotionCap/ThirdParty/MakeHuman/NOTICE.md) と ローカル検証（ローカル `PoseCompare/IKNext/MakeHuman/README.md`） を参照。

## 全身での比較

直立時の側面の膝曲がりは Full Body の Stance ON/OFF で比較する。検証は 膝の実験記録（ローカル `PoseCompare/IKNext/Knees/README.md`） を参照。

Replay → Compare IK → Full Body → Overlay で、元映像と正面・側面に生座標と四肢 IK を重ねる。Source と方式を選択し、XY / XY + Z を切り替える。まずは All frames で B のパンチと蹴りを確認する。表示範囲や奥行き換算については [設計書](Assets/libMotionCap/DESIGN.md) を参照。

## 異常検出と補間の検証

Replay → Compare IK の Balance と Filtered を比較する。B の Full #837、#851 で補間した位置を金色で確認できる。#1761 は実際に蹴り上げており、急変だけを根拠に補間しない。ライブの Preprocess Camera は既定 OFF。詳細は [設計](Assets/libMotionCap/DESIGN.md) と ローカル検証結果（ローカル `PoseCompare/IKNext/Preprocess/README.md`） に記録した。

## 2026-12-27 追加検証後の現在地

PoseLab の Replay → Compare IK で、Editor に対応する PoseCompare の比較データがある場合は Source から Recorded / Lite / Full を切り替えられる。これは計算済みの座標の選択であり、ライブの Inference settings による推論モデルの切り替えとは別の操作。

まず Lite で Split と Balance を比較。緑が XY のみ、青が Z 補助。録画 B の #900〜949 の左右、#1360 と #1423 のパンチ、#1761 の蹴りを確認する。Kinetic は前蹴り用の仮説で、Lite で膝が曲がりすぎる例あり。既定値は維持。実験の数値と手順は ローカルの検証記録（ローカル `PoseCompare/IKNext/README.md`） に保存。録画由来のファイルは共有対象外。

## 追記　2026-12-27 のモデル選定と補正実験

以下の追記を先行調査時点の記述より優先する。

- 第一候補は MediaPipe Lite。Full は比較用。Heavy は今回の候補から外す。
- 以前の実機テストでの本人の記憶に基づく目安は、Android（機種未確認）で Lite 約8～12 fps、Full 約5 fps。iPhone SE（第2世代）では Full 約12～16 fps、Lite は記録なし。実行条件・計測範囲は未確認。現行の PoseLab での測定値や OS 全体の性能差とは区別する。
- Full と Lite の切り替え基準は未決定。端末ごとに描画中の推論速度と動きへの追従性を測って判断する。
- Z なしで手足の前後方向も安定して推定できれば、MoveNet SinglePose Lightning を比較する。[公式の出力](https://www.tensorflow.org/hub/tutorials/movenet)は17点の画像座標とスコア。手足の向きに使う指先・かかと・つま先は別途扱う。
- PoseLab の Replay → Compare IK で、保存済みの座標から肘・膝の XY のみと Z 補助ありの比較が可能。ライブのモデル切り替えは実装済み。Unity 内で保存 JPEG を再推論する機能はない。詳しくは [設計書](Assets/libMotionCap/DESIGN.md) を参照。
- 録画 B の JPEG 再推論結果を現行の LimbSolver に通すと、XY のみでは右パンチ（Lite、1357～1363）と左パンチ（Full、1420～1426）で各7フレームとも手首が肩より奥に出た。角度と前後方向を別々に評価する。画角外の拳もあり、実測角度は不明。

2026-12-27 ｜ 対象は `libMotionCapByCamToAvatar`（Unity 6000.0.80f1）。別セッションで行った録画解析とモデル調査の共有。

**当時の目標と現在の対応状況**　同じ録画の Lite／Full 比較は、対応するローカル比較データがあれば Editor で利用できる。ライブのモデル切り替え、補正、Humanoid への適用も実装済み。

## 何を判断したいか

スマートフォンの単眼カメラで推定した動きをアバターに反映し、奥行きの誤差や左右の取り違えが見た目に与える影響を調べる。

**初期の検証方針** は Lite を本命、Full を比較用、Heavy を必要時のみの参考にすること。現在の PoseLab は Full で起動し、端末に応じて Lite に切り替えられる。XY と時刻を基本に、Z は補助情報として使う。補正をモデルから分離し、いずれ MoveNet の17点でも試せるようにする。大型モデルやライセンス調査を一からやり直す前に、末尾の実測と保留理由を参照。

## Unity で今できること

| 入口 | 現状と注意点 |
|---|---|
| `Assets/Scenes/PoseLab.unity`、`PoseLab.cs` | カメラ、骨格表示、立位基準、録画、リプレイ。Mirror はプレビューと正面骨格の表示用。関節 ID の入れ替わりとは分けて扱う。 |
| `Assets/libMotionCap/Runtime/PoseModel.cs`、`PoseTracker.cs`、`PoseSession.cs` | ライブラリの既定は Full／CPU。PoseSession でモデル・推論先の切替と任意の CPU 再試行に対応。VIDEO モード、33点。`ImagePoints` は画像正規化座標、`WorldPoints` は Y 上向き、Z はカメラから遠ざかる向き。配列は再利用されるので履歴に残す場合はコピーする。 |
| `Assets/libMotionCap/Resources/libMotionCap/` | `pose_landmarker_full.bytes` と `pose_landmarker_lite.bytes` の両方がある。Heavy は追加していない。 |
| `Assets/libMotionCap/Runtime/StandingPitch.cs` | 肩と腰の中点を結ぶ軸で直立時の傾きを測る。Set upright で約1.5秒静止。床面・骨長・カメラ外部パラメータの校正は行わない。 |
| `Assets/Scenes/PoseRecording.cs` | Editor では `PoseLabRecordings/<日時>/` に `camera.mjpeg`、`poses.jsonl`、`summary.csv` を保存。JSON のフレームごとの `offset` と `jpegBytes` で画像を読み、`ms` を推論時刻に使える。新しい録画では model に Full／Lite を記録する。旧録画では省略される。 |

**Replay は録画時の座標を再表示する。** モデルを切り替えても過去の推定値は変わらない。保存 JPEG からの再推論と、保存済み座標に対する補正の再実行は別々に扱う。JPEG 圧縮やランタイム差で、同じ Full でもライブ時と再推論時の結果は一致しないことがある。

## 次に作業するなら

1. **比較を再現する。** 保存 JPEG の再推論を検討する。既存録画の読み込み互換性を保ち、各クリップ・各モデルでトラッカーを作り直す。VIDEO モードでは先頭から時刻順に処理し、途中シークで過去の追跡状態を混ぜない。再推論結果は元の3ファイルに上書きしない。
2. **左右反転の補正を単独評価する。** 録画 B の900～949フレームを最初の再現例にする。正面で足首だけを見て反転させると、足の交差やターンを壊し得る。肩・腰・足首の並びと時間的な連続性を比較し、元の推定と補正結果を並べる。visibility が高い誤認もある。
3. **奥行きと接地を別々に評価する。** パンチ・キックの伸び、前屈中の軸足の滑り、復帰時の跳ねを確認。足の接地を固定したままキックできなくなる副作用や、平滑化の遅れも見る。Unity Humanoid に適用したら横・背面からも確認する。
4. **モバイルで判断する。** 端末の CPU／GPU、モデル、推論と描画の FPS、遅延、連続使用による性能低下を別々に記録する。PC で約30fpsだった録画速度は端末での推論性能を保証しない。

## 他プロジェクトとの境界

- 汎用処理は `Assets/libMotionCap`、記録・比較 UI は PoseLab 側に分ける。
- 奥行きの誤差や左右反転、背景の誤検出を想定し、このプロジェクトの録画を使って検証する。
- 録画は本人や室内が映るローカル資料。外部にアップロードしたり公開用に同梱したりしない。コードとモデルの利用条件は別に確認する。

## ライセンス調査の申し送り

調査での利用、ライブラリとしての再配布、アプリへの同梱について、それぞれ利用条件を確認する。非商用限定のモデルや権利関係が不明な重みは同梱候補から外す。以下は採用判断のための調査記録で、法的な承認を得たものではない。

| 候補 | 確認できたこと | 次の判断 |
|---|---|---|
| MediaPipe Lite／Full | [MediaPipe 本体](https://github.com/google-ai-edge/mediapipe/blob/master/LICENSE)は Apache 2.0。[Unity プラグイン](https://github.com/homuler/MediaPipeUnityPlugin)と同梱物もある。 | [モデルの出典と照合結果](Assets/libMotionCap/ThirdParty/MediaPipe/MODELS.md)と[同梱物の表記](Assets/libMotionCap/README.md#ライセンス)を参照。Resources 内の未選択モデルもビルドに含まれ得る。 |
| MotionAGFormer-XS | [コード](https://github.com/TaatiTeam/MotionAGFormer/blob/master/LICENSE)は Apache 2.0。[公式 README の配布表](https://github.com/TaatiTeam/MotionAGFormer#evaluation)は H36M 版と MPI-INF-3DHP 版を外部配布している。重みへの適用条項を確認できず、配布ファイル内の条件も未確認。 | **重みは未取得・未実行。** 評価目的でも利用可否を先に確認したい。問い合わせはまだ送っていない。 |
| PoseMamba-S | [コード](https://github.com/nankingjing/PoseMamba/blob/main/LICENSE)と[公式重み](https://huggingface.co/nankingjings/PoseMamba-weights)に Apache 2.0 表記。 | 権利面の根拠は比較的明確だが、CUDA 依存・双方向243フレームのため保留。学習データの条件と第三者コードは別途確認する。 |
| RTMW3D-X／RTMPose-t | 実験した RTMW3D-X は第三者による ONNX 変換版。RTMPose-t は別モデル。[MMPose の LICENSE](https://github.com/open-mmlab/mmpose/blob/main/LICENSE)だけでは各重みの配布条件まで確認できない。 | RTMW3D-X はローカル比較のみ。共有用の成果物に重みを含めていない。RTMPose-t は未検証。 |
| VideoPose3D 等 | [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/legalcode.ja)は利用目的に制約がある。[CC 公式 FAQ](https://creativecommons.org/faq/#does-my-use-violate-the-noncommercial-clause-of-the-licenses)参照。 | 非公開運用、無償機能、ONNX 変換だけで商用利用の問題が解消するとは扱わない。ほかの候補は付録参照。 |

[Human3.6M](https://vision.imar.ro/human3.6m/eula.php)の無償枠は学術利用限定。[MPI-INF-3DHP](https://vcai.mpi-inf.mpg.de/3dhp-dataset/)は公開ページから商用条件を確定できなかった。データセットの利用と学習済み重みの利用を混同しない。確認する場合はモデル名・配布 URL・対象バージョンを特定して回答を保存する。

**MotionAGFormer 作者への質問案（未送信）**

> I am evaluating motion capture for an independent Unity project using my own recordings. The library may later be open-sourced or used in a commercial fitness app for Android and iOS. For each MotionAGFormer-XS checkpoint (Human3.6M and MPI-INF-3DHP), could you clarify whether Apache 2.0 applies to the weights? Is local evaluation permitted? May I convert the weights to ONNX or TensorFlow Lite and redistribute them with an open-source library or a commercial app? Are any additional permissions, notices, or dataset-specific restrictions applicable?

自作コードと自作文書には [MIT](LICENSE) を採用。[Full と Lite](Assets/libMotionCap/ThirdParty/MediaPipe/MODELS.md) は Apache 2.0。配布時には同梱物ごとに条件を満たし、[Apache 2.0 第4条](https://www.apache.org/licenses/LICENSE-2.0#redistribution)のライセンス写し、変更表示、該当する NOTICE 等も確認する。

## 別セッションの解析結果を探す場所

- 調査メモ（ローカル `PoseCompare/camera-motion-research.md`） と PC 用の解析環境を、このプロジェクトの PoseCompare に移動済み。Unity の Assets 外に置き、フォルダ内の解析データ、モデル、Python 依存物等は Git 対象外にした。末尾の付録にも調査時点の判断を収録。
- PoseCompare/rtm_compare.csv で同一フレームを比較できる。angle_space が異なる数値は直接比較しない。
- run.py と rtm.py はスクリプトの場所を基準に録画やモデルを読む。結果は上書きされる。stats.py と rtm_stats.py は録画 ID と区間の固定指定がある。移動時点の POSELAB_HANDOFF.md の控えは PoseCompare にあり、以後はプロジェクト直下の本書を参照。

---

## 付録　スマホ単眼カメラでアバターを動かすための先行調査

2026-12-27 ｜ 個人プロジェクト `libMotionCapByCamToAvatar` の調査メモ。

**当面は MediaPipe Pose Landmarker Lite を基準に、2D 関節位置と動きの履歴を使った補正を試す。** 奥行きは補助情報として扱う。Full は比較用に残す。共通の補正処理ができたら、2D 専用の MoveNet Lightning も同じ録画で比較する。

### 何に使いたいか

スマートフォンのカメラだけで全身の動きをアバターに反映する。

動きに対する遅れが小さく、横や後ろから見ても手足が不自然に縮んだり、左右が急に入れ替わったりしないことを重視する。正面パンチ、前蹴り、足を開いた斜め前屈で確認する。

- Android・iOS の端末内で推論する。Unity でアバターを描画しながら、連続使用時の処理速度、発熱、遅延を測る。
- スマホ単体では画面を見ながら全身を映すため正面撮影になりやすい。外部ディスプレイがあれば、スマホを斜め前に置く選択肢もある。
- コード、学習済み重み、変換後のモデルについて、それぞれ再配布条件を確認する。

### 実際に試したモデル

| モデル | ファイル容量 | この PC の CPU 推論時間（中央値） | 判断 |
|---|---:|---:|---|
| MediaPipe Lite | 5.8 MB | 9.04 ms | 補正実験の第一候補。正面のパンチ・キックで手足が短くなりやすい。 |
| MediaPipe Full | 9.4 MB | 11.95 ms | 腕の伸びを表現しやすい場面がある。左右反転や奥行きの誤りは残り、実機の負荷に見合うか未確認。 |
| RTMW3D-X | 369 MB | 93.71 ms | 左右の安定性は有望。正面キックの奥行きは逆転し、モデル容量と処理負荷も大きいため PC 比較用に留める。 |

MediaPipe は Python 版 1.5.0 の VIDEO モードで、PoseLab と同じ重みを使用。時間は録画 B の6～70秒の区間。RTMW3D-X は ONNX Runtime の CPU 版で人物範囲を固定し、選んだ627フレームの初回を除いて集計。別の切り出し範囲でも172フレームを再評価した。人物検出、画像の読み出し、Unity 描画を含まない。測定区間・実行環境が違うため、スマホの FPS への換算には使わない。

#### 録画と比較方法

| 録画 | PoseLabRecordings のフォルダ | フレーム数 | 内容 |
|---|---|---:|---|
| A | `20261227_160858_939` | 1,938 | 頭が画角外。挙手時に腕も外れる。 |
| B | `20261227_162420_732` | 2,207 | 正面・横向きのパンチとキック。冒頭は無人。 |
| C | `20261227_172205_921` | 1,683 | 身体を約45度回したパンチ、キック、斜め前屈。途中で立ち位置を調整。 |
| D | `20261229_132722_913` | 1,950 | 正面動作と振り向き。Lite の短い誤反転も確認。 |
| E | `20261229_133007_943` | 1,303 | 横歩きと振り向き。Root と接地補正の比較用。 |

録画時の Unity の推定値と、保存した JPEG を再推論した値は区別する。下表は Lite と Full に同じ JPEG を与え、伸ばした場面の前後3フレームを含む7フレームで求めた肘・膝の推定角度の中央値。180°で伸展。フレーム番号は0始まり。

| 動作 | 録画・中心フレーム | Lite | Full |
|---|---|---:|---:|
| 正面パンチ 右／左 | B 1360／1423 | 108°／107° | 132°／139° |
| 斜めパンチ 右 1回目／2回目 | C 554／578 | 130°／133° | 120°／117° |
| 斜めパンチ 左 1回目／2回目 | C 604／620 | 123°／131° | 151°／158° |
| 横向きパンチ 右／左 | B 1591／1650 | 143°／137° | 154°／163° |
| 正面キック 右 | B 1761 | 69° | 95° |
| 斜めキック 右／左 | C 660／704 | 133°／102° | 153°／122° |
| 横向きキック 左 | B 1980 | 140° | 145° |

**斜め撮影は前蹴りで有望。** 正面と斜めの右キックでは、Lite の股関節から足首までの推定距離も31cmから66cmに伸びた。一方、斜め右パンチは拳が画面上端で切れ、Full では正面より肘が曲がった結果になった。別テイクで実際の関節角度やカメラ角度を測っていないため、精度の順位や最適な設置角度までは決められない。

#### アバターに適用するときに困ること

| 現象 | 観測したこと | 次に試す対策 |
|---|---|---|
| 未検出・誤検出 | A の検出率は Lite 72.8%、Full 67.3%。B の運動区間では 1,902 フレーム中 Lite 1,901、Full 1,902。録画時の B 冒頭では床の物を寝ている人と誤認した。 | 開始時に直立・全身の画角・人物の大きさを確認する。検出率と正しさを分けて評価する。 |
| 左右の取り違え | B のフレーム900～949で正面を向いていたのに、肩と腰の左右順が同時に逆になったのは Lite 11、Full 22、RTMW3D-X 0 フレーム。録画時には肩の visibility がほぼ1でも発生した。 | 肩・腰・足首と直前の姿勢を併用する。実際のターンや足の交差を誤って戻さないかも試す。 |
| 前傾・手足の伸縮 | B の録画時、正面から直立に見える複数の場面で推定前傾角は約5～18°。立位補正は未完了。正面キックでは RTMW3D-X でも足首と股関節の前後関係が逆転した。 | 立位基準、固定ボーン長、関節可動域を使い、Z が急変したときの影響を抑える。 |
| 前屈時の足の浮き・沈み | C の録画時、49.9秒付近で左右の足の推定高低差の中央値が約15cm。腰基準の座標だけでは、どちらが床からずれたかは分からない。 | 接地中の足を固定し、腰位置と膝を IK で調整する。キック時には固定を解除する。 |

斜め前屈（C 1080～1510）で左右足首の画像上の高低差が隣接フレーム間で変動した量の95パーセンタイルは Lite 20.8px、Full 9.6px、RTMW3D-X 3.9px。RTMW3D-X は画像上で安定していたが、3D の接地精度は未確認。RTMW3D-X の可視化用 SimCC 座標と MediaPipe の World 座標は単位・換算方法が異なるため、3D 角度の直接比較から除外した。

### 資料調査だけで保留した候補

| 候補 | 見送った理由・再検討する条件 |
|---|---|
| [MoveNet Lightning](https://www.kaggle.com/models/google/movenet/tfLite/singlepose-lightning-tflite-float16/1?tfhub-redirect=true) | モデルに Apache 2.0 表記。2D 17点で奥行き・かかと・つま先を直接取得できない。共通17点だけで補正が成立したら最初に比較したい。 |
| [RTMPose-t](https://github.com/open-mmlab/mmpose/tree/main/projects/rtmpose) | 軽量な2D推定。人物範囲の指定が必要。RTMW3D-X と同じ安定性を期待できるかは未検証。採用する重みの利用・再配布条件を確認してから比較する。 |
| [MediaPipe Heavy](https://ai.google.dev/edge/mediapipe/solutions/vision/pose_landmarker) | 今回は未測定。過去の Android での低速動作は使用モデルを特定できず、Heavy の実測値として扱わない。端末に余力がある場合の比較候補。 |
| [MotionAGFormer-XS](https://github.com/TaatiTeam/MotionAGFormer) | 2D から3Dを復元。27フレーム、220万パラメータ。コードは Apache 2.0。公開重みの条件が不明。中央フレームを使うなら30fpsで約433msの先読みが必要。重みの許諾と低遅延での動作を確認したい。 |
| [PoseMamba-S](https://github.com/nankingjing/PoseMamba) | [公式の重み](https://huggingface.co/nankingjings/PoseMamba-weights)にも Apache 2.0 表記。90万パラメータ、配布物18.1MB。標準設定は双方向・243フレーム、公式実装は専用 CUDA 演算を使用。短い過去入力だけでモバイル推論できるか不明。 |
| [MobileHumanPose](https://github.com/SangbumChoi/MobileHumanPose) | コードは MIT。学習済み重みの条件が未確認。[ONNX サンプル](https://github.com/ibaiGorordo/ONNX-Mobile-Human-Pose-3D)では身体の重なりに弱いとの報告あり。 |
| [Intel Human Pose Estimation 3D](https://github.com/openvinotoolkit/open_model_zoo/blob/master/models/public/human-pose-estimation-3d-0001/README.md) | 元モデルは Apache 2.0 表記。約19 GFLOPs の複数人向けモデルで、端末向けの優先度は低い。 |
| [PoseTrackerNet Lite](https://www.posetracker.com/model) | 1.4MB、39点。評価・開発は無料だが、商用稼働には有料契約等が必要。モデルの再配布制限もあり、公開ライブラリへの同梱は見送る。 |
| [VideoPose3D](https://github.com/facebookresearch/VideoPose3D/blob/main/LICENSE)、[SpinePose](https://github.com/dfki-av/spinepose)、[FMPose3D](https://huggingface.co/MLAdaptiveIntelligence/FMPose3D) | プロジェクトまたは学習済み重みに非商用制限があるため、本ライブラリへの同梱候補から外す。 |

### 再開するとき

1. **補正前後を同じ録画で比較する。** XY・信頼度・時刻を共通入力にし、Z と追加関節は任意にする。まず左右反転、次にボーン長と足の接地を個別に評価する。平滑化によるパンチの遅れも測る。
2. **画角の影響を切り分ける。** 頭上の拳と両足先が収まるようにし、正面・斜め・横で同じ動作を再撮影する。実際のターンも入れる。アバターは正面と横の両方から確認する。
3. **端末で判断する。** Lite と Full を低～中価格帯 Android と iOS で比較し、アバター描画中の推論時間、描画 FPS、追従遅延、発熱を記録する。MoveNet は同じ17点・同じ補正で比較する。

### 資料とデータの所在

- 元録画は `libMotionCapByCamToAvatar/PoseLabRecordings/` にある。映像・姿勢データは個人の検証用で、公開用リポジトリには含めない。
- 比較時の作業場所は `PoseCompare/`。MediaPipe は `run.py` と `stats.py`、RTMW3D-X は `rtm.py` と `rtm_stats.py`。比較表は `rtm_compare.csv`、切り出し変更時は `rtm_wide.csv`。PoseCompare 内は個人用のため Git 対象外。
- [BlazePose GHUM 3D モデルカード](https://storage.googleapis.com/mediapipe-assets/Model%20Card%20BlazePose%20GHUM%203D.pdf)では頭が見えない状態は想定範囲外。[RTMW3D-X の ONNX 配布版](https://huggingface.co/Soykaf/RTMW3D-x/tree/main/onnx)は第三者変換版で Apache 2.0 表記。[元のモデル](https://github.com/open-mmlab/mmpose/tree/main/projects/rtmpose3d)と配布版を区別する。
- ライセンス欄は調査時の公開情報。[Human3.6M の無償ライセンス](https://vision.imar.ro/human3.6m/eula.php)は学術利用限定。データセットの条件が重みに及ぶかは個別に確認する。許諾不明のモデルは評価利用と商用組み込み・再配布を分けて問い合わせる。
