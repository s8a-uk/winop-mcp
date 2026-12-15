# WinOp MCP

[English](README.md)

WinOp MCP は、Claude Code などの AI クライアントから Windows デスクトップを操作するための Streamable HTTP 対応 MCP サーバです。ウィンドウ一覧の取得、UI Automation ツリーの読み取り、スクリーンショット撮影、クリック・スクロール・ドラッグ・文字入力・キー操作などを行えます。主な用途は WSL2 上の Claude Code から Windows アプリを操作することですが、Windows 上の MCP クライアントからも利用できます。

単一のネイティブ実行ファイル（C# / .NET 10、NativeAOT）として動作します。`127.0.0.1:47800` と、WSL2 仮想アダプタが存在する場合はそのアドレスで待ち受け、`%LOCALAPPDATA%\winop-mcp\token.txt`（初回起動時に自動生成）の Bearer トークンを含むリクエストのみを受け付けます。ブラウザ起点の `Origin` ヘッダを含むリクエストは `403` で拒否します。

## 動作環境

- **実行環境:** Windows 10 バージョン 2004（Build 19041）以降、または Windows 11（x64）。リリース版の実行ファイルにはコード署名が付いていないため、初回起動時に Windows SmartScreen の確認画面が表示される場合があります。
- **ソースからのビルド:** x86-64 ホスト上の Docker および Docker Compose（WSL2 または Linux 上で実行。ホスト側に .NET SDK は不要）。WSL2 から Windows 側の検証スイート（`make verify*`）を実行する場合は、あわせて `jq`、`python3`、認証済みの GitHub CLI（`gh`）が必要です。

## インストール

1. [Releases](../../releases) から `winop-mcp-v<version>.zip` をダウンロードして展開します。
2. 展開したフォルダで PowerShell を開き、インストーラを実行します。
   - **Windows クライアントのみで利用する場合**（管理者権限は不要）:
     ```powershell
     powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
     ```
   - **WSL2 からも利用する場合**（ポート 47800 の受信ファイアウォール規則を追加するため、自分の Windows アカウントで管理者として実行した PowerShell で実行。別アカウントの管理者資格情報で昇格すると、その管理者側のプロファイルにインストールされます）:
     ```powershell
     powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -Firewall
     ```
   `install.ps1` は WinOp を `%LOCALAPPDATA%\winop-mcp\WinOp\` に配置し、サインイン時の自動起動を登録します。別のポートを使う場合は `-Port <1-65535>` を指定します。
3. 初回起動を行い、`%LOCALAPPDATA%\winop-mcp\token.txt` を生成します（`-Port` を変更した場合は、`install.ps1` が表示する `Start-Process` コマンドで起動してください）。
   ```powershell
   explorer.exe "$env:LOCALAPPDATA\winop-mcp\WinOp\WinOp.exe"
   ```

### Claude Code（WSL2）からの接続

WSL2 上で、`install.ps1` が表示した `bash ... register-claude.sh` コマンドを実行し、続いて出力されたコマンドを実行します。Bearer トークンは Claude Code の設定ファイルには保存されず、接続のたびに `winop-headers.sh` が `token.txt` を読み込み、WSL アダプタの IP が変わっていた場合は送信を拒否します。

> **WSL2 の NAT モードに関する注意:** Windows を再起動すると、WSL2 仮想アダプタの IP アドレスが新しく割り当て直されます。再起動後は `register-claude.sh`（既定以外のポートを使う場合は `WINOP_PORT=<port>` を付与）と出力されたコマンドを再実行してください。WSL2 の mirrored モード（`127.0.0.1` 経由）にも対応していますが、実機では未確認です。

### Claude Code（Windows）からの接続

あらかじめ WinOp を一度起動し（上記手順 3）、`token.txt` が作成されていることを確認してから実行します。

```powershell
claude mcp add -s user --transport http winop http://127.0.0.1:47800/mcp --header "Authorization: Bearer <contents of %LOCALAPPDATA%\winop-mcp\token.txt>"
```

なお、この方法ではトークンが Claude Code のユーザ設定ファイル（および直接入力した場合はシェルのコマンド履歴）に保存されます。

### 運用（疎通確認・停止・更新・ログ）

- **動作確認:** `& "$env:LOCALAPPDATA\winop-mcp\WinOp\WinOp.exe" --selfcheck`（トークン・UIA ルート・Direct3D デバイスを検査し、`%LOCALAPPDATA%\winop-mcp\log\selfcheck.txt` にも書き出します）を実行するか、`mcp-call.ps1`（Windows）／`wsl/mcp.sh`（WSL2）で `status` を呼び出します。
  ```powershell
  powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\winop-mcp\WinOp\mcp-call.ps1" http://127.0.0.1:47800/mcp tools/call '{"name":"status","arguments":{}}'
  ```
- **停止:** `taskkill /im WinOp.exe`（`medium` モードの場合。`uiaccess` / `admin` モードの停止には管理者権限のプロンプトが必要です。詳細は `install.ps1` の出力を参照）。
- **更新:** 新しいリリース zip を展開して `install.ps1` を再実行します（稼働中のプロセスを停止して置き換え、`token.txt` は維持されます）。
- **ログ:** `%LOCALAPPDATA%\winop-mcp\log\winop.log`（5 MB でローテーション。ツール名・所要時間・エラーコードのみを記録し、トークン・ウィンドウタイトル・入力文字は記録しません）。

### アンインストール

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\winop-mcp\WinOp\uninstall.ps1"
```

ファイアウォール規則が作成されている場合（`-Firewall` を付けた場合、または Windows の確認画面で「許可」を押した場合。WSL2 利用者の大半が該当します）は、**管理者として実行した PowerShell** から `uninstall.ps1` を実行してください。`-Purge` を付けると `token.txt` やログもまとめて削除されます。`-Mode admin` または `-Mode uiaccess` でインストールした場合は、管理者権限の PowerShell で `%ProgramFiles%\WinOp\` の**外**のカレントディレクトリから `%ProgramFiles%\WinOp\uninstall.ps1` を実行してください。

## 提供ツール

`status`, `list_windows`, `snapshot`, `screenshot`, `focus_window`, `click`, `scroll`, `drag`, `type_text`, `press_keys`, `invoke`, `set_value`

各ツールの引数・戻り値・エラーコードは、MCP クライアントに公開されるツール説明文に定義されています。

## 安全性と制限事項

- **一時停止キー:** `Ctrl+Alt+Shift+Backspace` で AI からの操作を一時停止し、もう一度押すと再開します。停止中は赤いバッジが表示されます。停止されるのは入力系ツール、`invoke`、`set_value`、および最小化ウィンドウの `screenshot` です。`list_windows`、`snapshot`、および最小化されていないウィンドウの `screenshot` は引き続き動作します。停止状態は保存されないため、WinOp を再起動すると解除されます。これはデスク前での操作を止めるための利便機能であり、セキュリティ境界ではありません。同じ整合性レベルで複数の WinOp が動いている場合はすべて同時にトグルされます（状態を揃えて利用してください）。また、管理者権限のウィンドウが前面にある間は、通常権限の WinOp のフックには停止キーが届きません。
- **物理入力の優先:** 直近 1 秒以内にマウスやキーボードの物理入力があった場合や、対象ウィンドウが前面から外れた場合、入力ツールは拒否または途中停止します。
- **単一ユーザ端末前提:** トークンファイルは同一 Windows ユーザで動くすべてのプロセスから読み取り可能であり、平文 HTTP ではクライアント側からサーバの身元を検証できません。複数人で共有する PC では、別のローカルユーザが先にポートを占有してトークンを受け取れてしまいます。自分だけが使う端末で利用してください。
- **権限レベル:** 既定の `medium` モードは通常権限で動作し、管理者権限のウィンドウに対して UI Automation 要素の読み取りや入力操作はできません（スクリーンショットと子ウィンドウの `WM_GETTEXT` 文字列は読み取れます）。オプションの `uiaccess` / `admin` モードでは管理者ウィンドウを操作できますが、同一ユーザの通常プロセスが UAC なしでインストール済みの `WinOpUiAccess.exe` を起動して `token.txt` 経由で利用できるため、**手動で起動している間だけでなく、`uiaccess`（または `admin`）モードがインストールされている間ずっと**この権限昇格の経路が成り立ちます。必要なときだけインストールし、不要になったらアンインストールしてください（詳細は [scripts/install.ps1](scripts/install.ps1) を参照）。`uiaccess` 版はローカル自己署名証明書を `LocalMachine\Root` に信頼登録する必要があるためリリース zip には含めていません。利用する場合はソースから `make build-uia sign-uia deploy-uia` でビルド・署名してください。
- **画面上のテキストは信頼できない入力:** ウィンドウタイトル、UI Automation の要素名・値、スクリーンショットはそのままモデルに渡されます。画面上のテキスト（Web ページ、メッセージ、ファイル名など）にプロンプトインジェクションが含まれる可能性があるため、モデルの操作内容は必ず確認してください。
- **動作の可視化:** 操作対象のウィンドウには色付きの枠が表示され、動作中は画面右下にステータスバッジが表示されます（Windows の表示言語が日本語の場合は日本語、それ以外は英語）。

## ビルドとテスト

ビルドはすべて Docker コンテナ内で実行します（x86-64 ホストの WSL2 または Linux から実行。ホスト側に .NET SDK は不要）。ビルドした Docker イメージには `xwin` で取得した Microsoft CRT / Windows SDK ライブラリが含まれるため、公開レジストリへ push しないでください。

- `make test` — 単体テストを実行
- `make build` — `out/WinOp/WinOp.exe` をビルド
- `make package` — リリース配布用のレイアウトを作成（事前に `make build` が必要）
- `make deploy` — `%LOCALAPPDATA%\winop-mcp\WinOp\` へ配置（事前に `make build` と稼働中 `WinOp.exe` の停止が必要。自動起動やファイアウォール規則は登録しません）

Windows 側の統合テスト（WSL2 から実行。実行中はマウスやキーボードに触れないでください）:

- `make verify-local` — 主要な一部ターゲットで検証
- `make verify` — 固定された [winop-ui-targets](https://github.com/s8a-uk/winop-ui-targets) リリースの全ターゲットで検証

## セキュリティ

脆弱性の報告方法およびセキュリティモデルについては [SECURITY.md](SECURITY.md) を参照してください。

## ライセンス

MIT ライセンスです。詳細は [LICENSE](LICENSE) および [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) を参照してください。
