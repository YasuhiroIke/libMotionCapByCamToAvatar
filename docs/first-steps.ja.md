# はじめての PoseLab

[README に戻る](../README.ja.md) · [English](first-steps.md)

**ゴールは、自分が片腕を伸ばした瞬間を、アバターの横から見ることです。** 用意するのは Web カメラと Unity Editor です。自分のアバターや既存の録画、追加モデルは必要ありません。

## 1. PoseLab を開く

リポジトリがすでに手元にある場合は、そのフォルダを使います。初めて取得する場合は、ターミナルで次を実行します。

```sh
git clone https://github.com/YasuhiroIke/libMotionCapByCamToAvatar.git
```

1. Unity Hub で、`Assets`・`Packages`・`ProjectSettings` が並ぶフォルダをプロジェクトとして追加し、**6000.0.80f1** で開きます。初回のインポートが終わるまで待ちます。
2. Unity の Project ウィンドウで **Assets → Scenes → PoseLab** をダブルクリックします。
3. Game ビューを横長にして、Editor 上部の ▶ を押します。カメラの使用許可を求められたら許可します。

**確認ポイント**　Game ビューの左上に **POSE LAB**、左にカメラ映像が表示されます。初回は **No recordings** と出ていても正常です。

### スマホ用レイアウトで試す場合

同じシーンの Hierarchy で **Pose Lab** を選び、Inspector で **Layout** を切り替えます。初期値の **Auto** はモバイル環境で Mobile、それ以外で Desktop を選びます。Editor では **Mobile** を指定し、Game ビューを 9:16 と 16:9 に切り替えて試せます。以下の第2節以降は Desktop の手順です。

**インカメラに切り替えるには**

PoseLab は起動時に Unity のカメラ一覧の先頭を開きます。背面カメラが映ったら、録画前にライブ画面右下の **Settings** を開き、設定パネル左下の **Next camera** をタップします。カメラが複数ある場合は、自分が映るまで繰り返してください。**Retry camera** と表示される場合は、カメラの使用許可を確認してからタップしてください。

1. Mobile は Standard で開始します。縦画面はカメラの下、横画面はカメラの右に、正面と側面を並べます。両足首まで映し、腕を下ろして少し直立します。
2. **Settings** で体型、Root、Foot Lock、Smooth、Blend、Lens を切り替え、**Done** で戻ります。横歩きには **Root: Horizontal** を試してください。**Reset** で原点と直立基準を取り直せます。
3. **Record** で手動録画、**5s + 30s** で5秒待ってから30秒の録画です。どちらも背景を含むカメラ映像と検出結果が保存されます。カウントダウンは **Cancel timer**、録画中は **Stop recording** で中断できます。
4. **Clips → Older / Newer → Replay** で録画を開きます。**Play**、**−1 / +1**、タイムラインのドラッグで移動します。**Settings → Tracking settings** で入力頻度や先読みを変更できます。**Live** でカメラに戻ります。

Mobile の再生開始時は Filtered、MakeHuman、Neutral: Rest、Stance ON、Lookahead OFF です。Foot Lock はライブの設定を引き継ぎます。

## 2. 骨格の動きを確かめる

初期モデルは **Full** です。PC は FPS 下の **Inference settings**、スマホは **Settings → Inference settings** を開き、**Full** または **Lite** を選んで **Apply** を押します。**Active** は使用中の設定、**Selected** は適用前の選択です。**Cancel** で変更を破棄できます。録画中とタイマー待機中は切り替えできません。

切り替え中は一時的に表示が止まることがあります。表示される ms は初期化と初回推論の合計です。姿勢の履歴もリセットされるので、一度直立してから FPS を比べてください。再生時の **Recorded Full** / **Recorded Lite** は録画時のモデルを示します。旧録画には **Recorded** と表示されます。

**推論先の比較**　Android／iOS 実機では **Inference settings** で **CPU** または **GPU** を選べます。モデルと推論先をまとめて **Apply** で反映できます。PoseLab の初期値は Android／iOS 実機で Full／GPU、Unity Editor で Full／CPU です。推論先だけの変更ならカメラは開いたままです。GPU の初期化・推論で例外が発生すると PoseLab は CPU で再試行します。画面の **Active** とログ・録画の **Delegate** は使用中の推論器の設定を示します。全演算が GPU で動く保証はありません。同じモデルとカメラ条件で切替直後を除き、**PoseLab: Perf** の推論時間と FPS を比較してください。

**カメラの比較**　スマホは **Settings → Camera settings**、PC はライブ映像の上の **Camera settings** を開きます。**Request size** と **Request fps** は押すたびに候補が切り替わります。両方を **Auto** にすると端末任せです。解像度・FPS・回転方式の変更は **Apply + restart** で反映し、直立基準を取り直します。**Cancel** は変更を破棄、**Defaults** は初期値を選択します。録画中とタイマー待機中は変更できません。

- 上段の **Requested** は適用済みの要求値、**Input** は実際のカメラ画像、**View** は正立後のサイズです。要求 FPS と右上の推論 FPS は異なります。
- **Pixels**（初期値）は推論前に画像を回転、**Points**（実験用）は入力画像を回さずに推論してから座標を回転します。録画はどちらも正立で保存します。Points で追跡が不安定な場合は Pixels に戻してください。
- 同じ向き・モデル・録画なしで、まず 640×480・30 fps のまま Pixels と Points を比べます。次に 480×640 を要求して Input が変わるか確認します。ログの `Camera` の内訳は `Read`（取得）、`Orient`（上下反転・回転）、`Set`（テクスチャへのコピー）、`Apply`（更新呼び出し）です。

**実機で録画負荷を測る**　Android Logcat、iOS の Xcode デバッグコンソール、または Unity Console で `PoseLab: Perf` を検索します。同じモデルとアバターで録画前・録画中・停止後を各10秒ほど比べてください。ライブ入力中は約2秒ごとにログが出ます。切り替え時は短い集計も出るため、比較には切り替え直後を避け、通常の約2秒間の集計を使います。`n` は区間内の入力数です。

- `FPS` は秒あたりの推論入力数です。各時間は入力1件あたりの平均ミリ秒で、モデル切り替え時の初回推論は除きます。
- `Camera` は画像取得と向き補正、`Inference` は推論、`Diagnostic` は診断表示用の補正と直立判定、`Solve` はライブの姿勢推定、`Avatar` は補間を含むアバター更新です。GPU 描画やフレーム待ちは含みません。
- `Record` は `Prep`（画像の上下反転など）、`JPEG`（圧縮）、`JSON`（座標の整形）、`Write`（CSV 作成・書き込み・定期フラッシュ）の合計です。

カメラに正面を向き、頭から両足まで映る位置に立ちます。片腕をゆっくり上げ、**Tracking** の表示と、腕について動く骨格を確認してください。

- 別のカメラが映ったら **Next camera** を押します。**Mirror ON / OFF** はプレビューの左右を切り替えます。
- **NO REFERENCE** のままでも録画できます。直立時の傾きを測りたい場合だけ **Set upright / 1.5 s** を押し、計測が終わるまでまっすぐ立ちます。

### 録画せずにアバターを動かす

カメラ画面右上の **Avatar: Off** を押すたびに **Standard → SD → SuperSD → Off** と切り替わります。全身を映し、腕を下ろして正面を向き、**Neutral: Ready** が出たら片腕を前に伸ばしてみましょう。中央が正面、右が側面です。**Reset** で基準姿勢を取り直せます。

ライブでは **Filtered・MakeHuman・Rest・Stance・XY + Z** を使い、未来のフレームを参照しません。直立の基準は自動で測ります。**Set upright / 1.5 s** は骨格表示用です。

- **Blend: Fast** は直前の姿勢から最新の姿勢に短時間で追いつきます。**Soft** はゆっくり、**Off** は即時反映です。
- **Smooth** は細かな震えを抑え、**Foot Lock** は接地した足の滑りを抑えます。
- **Root** はライブと再生のアバターで共通です。クリックするたびに **InPlace**（初期設定、定位置）→ **Horizontal**（左右）→ **GroundPlane**（左右・前後）→ **Full**（上下も含む）→ **TorsoX**（足が見切れる場合の左右移動、実験版）と切り替わります。ライブは **Lens** の右、再生は **Stance** の右にあります。横歩きはまず Horizontal で試してください。
  - **TorsoX** では顔・両肩・両腰を映し、腰の下に画面高の15%以上の余白を残して約0.5秒直立します。カメラとの距離は一定に保ちます。足が見切れたら **Foot Lock OFF** で比較してください。
  - 従来の移動モードではカメラを固定し、両足首まで映して最初に少し直立してください。**Stand still** が消えると腰の中央が移動の原点になります。ライブでは **Reset** で取り直せます。再生では録画の冒頭から原点を計算します。
  - 前後は体の見かけの大きさからの推定です。Ortho でも移動推定には垂直画角 50° を仮定します。屈伸や振り向きで前後にずれることがあります。Full は腰の上下を優先するため足が浮いたり沈んだりすることがあります。
- **Lens: Ortho** は平行投影です。カメラがやや下から見上げている場合は、垂直画角50度・仰角10度の設定も試せます。切り替えたら腕を下ろして基準を取り直します。

## 3. 短い動きを録画する

**Record を押すと、背景を含むカメラ映像と姿勢データがローカルに保存されます。** 映したくないものがないか、先にプレビューで確認してください。

1. 左下の **Record** を押します。**REC** とフレーム数が表示されます。
2. 腕を下ろして約2秒静止し、片腕を肩の高さでカメラに向かってゆっくり伸ばします。少し止めてから戻します。手が画面内に収まるようにします。
3. **Stop recording** を押します。**Saved … frames** と録画名が出たら、Unity の再生モードを続けたまま **Replay** を押します。

**一人で全身を撮る場合**は、通常の Record の代わりに右下の **Record 30 s / 5 s delay** を押します。5秒の準備時間の後に録画が始まり、30秒で自動停止します。開始前は **Cancel timer**、録画中は **Stop recording** で中止できます。下の案内に沿って、直立、両足を置いた重心移動、横への一歩と戻り、交互の膝上げ、振り向きと正面への戻り、最後に直立を試します。

保存されるのはカメラ映像と補正前の検出結果などです。アバターの見た目や補正の設定は録画に焼き込まれません。ライブの初期設定に近づけるには **Recorded・All frames・Filtered・Hand overlap ON・MakeHuman・Neutral: Rest・Stance ON・XY + Z・L/R: ON・Lookahead OFF** にします。**SIDE** を開き、**Offscreen ON** とレンズを確認します。**Blend: Fast・Smooth ON・Foot Lock ON** にして **Root** も揃えます。Foot Lock の初期値はライブが ON、Desktop 再生が OFF です。録画開始前の推定履歴は再生に含まれません。

## 4. アバターで再生する

| 操作 | 確認すること |
| --- | --- |
| 画面下の **Compare IK** を押し、**Full Body** を選ぶ | ボタンが **Original view** に変わり、右上に **Avatar: Off** が現れます。 |
| **Filtered** を押し、**XY + Z** を選ぶ | 画像上の位置に奥行きの手掛かりを加えた推定を試せます。**Source: Recorded** はそのままで構いません。 |
| **Avatar: Off** を1回押す | **Avatar: Standard** に変わり、検出できたフレームで正面と側面にアバターが現れます。 |
| 画面下の **Play** を押し、腕を伸ばしたところで **Pause** | スライダーか **<** と **>** でコマを選べます。右の **SIDE** で手首と肩の前後関係を見てみましょう。 |

**Avatar: Standard** をもう1回押すと **Avatar: SD** に切り替わります。同じコマで、肘の曲がり方と、体型によって変わる手の届く位置を見比べてください。

| 標準体型 | SD 体型 |
| :---: | :---: |
| <img src="images/standard.png" width="210" alt="標準体型の側面。右腕を前に伸ばしている"> | <img src="images/sd.png" width="210" alt="同じ姿勢のSD体型。短い腕で前に手を伸ばしている"> |

## 5. 奥行きを比べる

一時停止したまま **Avatar: SD** を押すと、身長72 cm、頭の高さ36 cmの2頭身の **SuperSD** に切り替わります。標準は約177 cm、SD は約126 cmです。**Avatar: SuperSD** を押して **Avatar: Off** に戻し、**Overlay** を選びます。金色が元の骨格です。**XY** では緑、**XY + Z** では青の骨格と重なります。正面では同じように見える腕が、側面ではどちらを向いていますか？

**XY + Z** でも、手前と奥を取り違えることがあります。別の動きを録るには **Back to camera** を押します。終わるときは Unity 上部の再生モードを解除します。

## 困ったとき

| 表示・症状 | 試すこと |
| --- | --- |
| **Camera access denied** / **No camera found** | OS で Unity Editor のカメラ使用を許可し、接続を確認して **Retry camera** を押します。 |
| **Looking for a person** / **No pose** | 全身が明るく映るよう位置を調整します。再生中なら、全身が映っているコマに移動します。 |
| **Replay** が押せない | 録画中なら停止します。初回は1フレーム以上保存すると使えます。 |
| **Source: Recorded** が押せない | 通常の状態です。切り替えには別途作成した比較データが必要です。ライブのモデル変更はカメラ画面の **Inference settings** から行います。 |
| **Avatar: Off** が見当たらない | ライブでは右上を確認します。再生中は **Compare IK → Full Body** を選びます。表示中はボタンに体型名が出ます。 |

## 録画の保存場所

Editor のカメラ画面で **Open folder** を押すと `PoseLabRecordings/` の場所を確認できます。録画ごとのフォルダに `camera.mjpeg`（映像）、`poses.jsonl`（姿勢と時刻）、`summary.csv`（集計）が入ります。**Hide video** は画面表示だけを切り替えます。保存済みの映像は残ります。

**Android 10 以降で PC に録画を取り出す**

1. 録画を停止し、モバイル画面の **Clips → Older / Newer** で日時を選びます。
2. **Export to Downloads** を押し、**ZIP saved to Downloads** が表示されるまで待ちます。元の録画はアプリ内に残ります。ZIP にはカメラ映像も含まれるので、共有先に注意してください。
3. 端末の「ダウンロード」から `PoseLab_日時.zip` を PC にコピーし、Unity プロジェクト直下の `PoseLabRecordings/` に展開します。`PoseLabRecordings/日時/poses.jsonl` のように、日時フォルダが直接入る形にします。Editor の Play モードを開始し直して録画を選びます。

さらに比較条件を試す場合は、手元の [PoseLab_Guide.html](../PoseLab_Guide.html) をブラウザで開いてください。「録画 A」「録画 B」などは開発時の個人録画を指します。元映像やフレームごとの姿勢データは公開していません。ガイドの「#1423」などはその録画内のコマ番号です。自分の録画では、同じ動きをした瞬間を探してください。
