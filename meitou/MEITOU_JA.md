# MeitouClient での Nitoryu

*English: `MEITOU.md`. Русская версия: `MEITOU_RU.md`. 中文: `MEITOU_ZH.md`.*

*この日本語の説明は機械翻訳です。おかしいところがあれば、Workshop の討論ページで教えてください。*

みなさんこんにちは！Nitoryu が [MeitouClient](https://github.com/VlcekM/MeitouClient) でも動くようになりました。Workshop のアイテムもフォルダも同じです。元の Kenshi ではこれまで通り RE_Kenshi が C++ プラグインを読み込み、Meitou ではクライアントが専用の C# 版を読み込みます。別に入れるものはありません。

中身は元の Kenshi の版と同じです：二刀、段位、技、受け、アニメーション、訓練用人形、設定、四つの言語。セーブは両方で使えて、二刀流のスキル、段位、ボタンの状態はキャラクターに残ります。

## 必要なもの

- **MeitouClient 0.46.2 以降。** そちらでは RE_Kenshi は不要です。
- **他の Nitoryu 移植版はオフにしてください**（`MeitouNitoryu`、`MeitouNitoryuPort`）。もう必要ありません。二つの移植版が同時に動くことはなく、mod リストで上にある方が起動し、もう一方はゲーム内に通知が出ます。レベルは引き継がれます。

## 知っておくこと

1. **協力プレイに対応しました。まだ出来たばかりです。** 全員が同じバージョンの mod を使ってください。戦闘の設定はサーバーのもの、マークとアニメーションは各自のものになります。
2. **設定**はゲーム内にあります：設定、MOD、Nitoryu。`Nitoryu.ini` と FCS も使えますが、ゲーム内のページが優先です。Mod Config Menu は不要です。
3. **再起動が必要な設定が二つ**あります。どれかはヒントに書いてあります。
4. **Nitoryu の C++ アドオンは Meitou では読み込まれません。** アドオンには C# 版が必要です。API は `Nitoryu.Api.dll` にあります。
5. **MOD を外す場合：** セーブは MOD なしでも読み込め、キャラクターの数値は残ります。ただし MOD なしでセーブすると、建てた二刀用訓練人形は消えます。Meitou は存在しない MOD の建物を破棄するためです。
6. **NUE（Native UI Enhancement）に対応しています。** ボタンは NUE の Primary I スロットの角にあります。NUE の Barter ページには表示されません。

## うまく動かないとき

Bug Reports に、何が起きたか、再現の仕方、mod の一覧、Meitou のバージョン、クライアントのログを書いてください。キャラクターを選んでコンソールで `nitoryu-status` と入力し、その結果も付けてもらえると助かります。

## ソースコード

GPL-3.0。このバージョンのソース：https://github.com/enths0/Nitoryu/tree/meitou-v1.0.1/meitou
