# SuperNewRoles AI+（非公式・かるわか版）

本家 SuperNewRoles 3.3.0.6 に「AI」ボタンを足した版です。
部屋主が、MCP でつないだ自分の AI（Claude など）に、役職の編成やゲーム設定をおすすめに変えてもらえます。

- 公式（SuperNewRoles チーム）とは関係のない非公式版です。**不具合を公式に報告しないでください。**
- 公式への報告・統計の送信・自動更新は止めてあります。
- SuperNewRoles 3.3.0.6 がもとです。

## 導入方法

1. ふつうに SuperNewRoles 3.3.0.6 を導入した Among Us を用意する（別フォルダにコピーしておくのがおすすめ）
2. [Releases](https://github.com/kaikomziu/snr-aiplus/releases) から `SuperNewRoles.dll` をダウンロードし、`BepInEx\plugins\SuperNewRoles.dll` を置きかえる
3. `BepInEx\patchers\SuperNewRolesUpdatePatcher.dll` があれば消す（残っていると公式版に戻されます。AI+ も起動時に無効化します）

## 使い方

1. 部屋を作り、開始前の画面（ロビー）で右上の **「AI」** ボタンを押す
2. パネルの **「オンにする」** を押す（接続先 `http://127.0.0.1:38710/mcp` が自動でコピーされます）
3. 自分の AI にこのサーバーをつなぐ（下の「つなぎ方」）
4. AI に「Among Us の役職と設定を、8 人でわいわい遊べるおすすめにして」などと頼む
5. 気に入らなければパネルの **「元に戻す」** で、AI が変える前の状態に戻せます

- ボタンは**部屋主・開始前の画面のときだけ**出ます。試合中やゲスト側では出ず、AI からの操作も断ります。
- サーバーは**自分の PC の中（127.0.0.1）からだけ**つながります。ほかの PC やブラウザのページからはつながりません。
- AI が変えた設定は、ふだんの設定と同じように保存され、ほかの参加者にも反映されます。

## つなぎ方

### Claude Code

```powershell
claude mcp add --transport http snr-aiplus http://127.0.0.1:38710/mcp
```

### Claude デスクトップアプリ

`claude_desktop_config.json` に次を足して、アプリを再起動します（Node.js が必要）。

```json
{
  "mcpServers": {
    "snr-aiplus": { "command": "npx", "args": ["-y", "mcp-remote", "http://127.0.0.1:38710/mcp"] }
  }
}
```

ほかの AI アプリも、「Streamable HTTP」の MCP サーバーとして上の URL を登録すればつながります。
38710 番が使われているときは 38711〜38719 番を使います（パネルに出る接続先を見てください）。

## AI が使える道具

| 道具 | できること |
|---|---|
| get_lobby_state | 参加者・人数・マップ・モード・バニラの主な設定・今出る役職を見る |
| list_roles | 役職の一覧と今の編成（人数・確率）、役職ごとの細かい設定を見る |
| set_roles | 役職の人数と確率を変える（指定しなかった役職を全部出なくすることもできる） |
| set_role_options / set_options | 役職ごとの設定や、MOD の設定を変える |
| list_options | 役職以外の MOD の設定を見る |
| set_vanilla_settings | インポスター数・キルクール・移動速度・視界・会議・タスク数・マップなどを変える |
| say | 部屋主へのメッセージ（パネルと自分のチャット欄に出る。全員に送ることもできる） |
| undo_changes | AI が変える前の状態に戻す |

## 変えたファイル（本家からの差分）

- `SuperNewRoles/AiPlus/AiPlusMcp.cs` … MCP サーバー（自前の小さな HTTP サーバー）
- `SuperNewRoles/AiPlus/AiPlusTools.cs` … AI が使う道具と「元に戻す」
- `SuperNewRoles/AiPlus/AiPlusUI.cs` … ロビーの「AI」ボタンとパネル
- `SuperNewRoles/AiPlus/MiniJson.cs` … AI とのやりとりに使う小さな JSON の読み書き
- 公式への報告・統計・自動更新を止める変更（Analytics / Encryption / PatcherUpdater / VersionUpdates / RequestInGame）
- `Patches/ShowLogos.cs` … タイトル画面の版表示に「AI+ (非公式) by かるわか」

## ビルド

```powershell
cd SuperNewRoles
dotnet build SuperNewRoles.csproj -c Release "-p:Build=<SuperNewRoles を入れた Among Us のフォルダ>\BepInEx"
```

できた `bin\Release\net6.0\SuperNewRoles.dll` を、ゲームの `BepInEx\plugins` に入れます。

- ゲームの中には System.Text.Json が 6.0 しかありません。MOD は 8.0 を参照してビルドされるので、System.Text.Json を使うとゲーム内で読み込みに失敗します。JSON は `AiPlus/MiniJson.cs`（自前）を使うこと。

SuperNewRoles は GPL-3.0 です。この版も GPL-3.0 に従います。公式（SuperNewRoles チーム）とは関係ありません。
