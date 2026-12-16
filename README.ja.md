# ソースとビルド

[English](README.md) | [日本語](README.ja.md)

`src/`にC#・WPF XAML・プロジェクト・テスト、`locales/`に翻訳を配置しています。
アプリとnative DLLは、リポジトリの隣接する`binary/`に分けています。

## 必要な環境

Windows 10/11 x64、.NET Framework 4.8、PowerShell。
コンパイルと97件の単体テストにはコントローラーやViGEmBusは不要です。ビルドスクリプトでは、バイナリー版のnative DLLも配布用にコピーします。
完成したアプリの実行にはViGEmBusとnative DLLが必要です。

## ビルド

このフォルダーで実行します。

```powershell
.\Build.ps1
```

既定の出力先は`../binary/`、中間ファイルは`.build/`です。
`../binary/native/`のDLLは`dependencies.json`のSHA-256で照合します。
カスタム出力にもconfig・翻訳・native DLL・説明書・ライセンスをコピーします。
起動中のEXEを出力先にしている場合は、アプリを終了してからビルドしてください。

```powershell
.\Build.ps1 -BuildDirectory .\.build -OutputDirectory C:\Build\Switch2XInput
```

## ソース単独ZIPからビルドする

バイナリーZIPも展開し、その`native`フォルダーを指定してください。
ソース用フォルダーにはEXE・DLLや個人の設定を含めていません。

```powershell
.\Build.ps1 -NativeDirectory C:\Downloads\Switch2XInputTray\native
```

DLLが見つからない場合やSHA-256が一致しない場合は、ビルドスクリプトがエラーを表示します。
ネットワークからの取得やドライバーのインストールは行いません。
Visual Studioで開く場合は[src/Switch2XInputTray.csproj](src/Switch2XInputTray.csproj)を使います。

## 画面の検証と翻訳

ビルド後、デバイスを操作せずに日本語・英語の画面を描画して確認できます。

```powershell
.\.build\ProtocolTests.exe --ui .\.build\preview
```

通常のBuild.ps1では97件の単体テストを実行します。
テストEXEのWindows統合テスト用引数は自動では実行しません。
翻訳ファイルの追加・編集は[locales/README.txt](locales/README.txt)を参照してください。

### ゲームパッドの同時押し

最初に選んだXboxボタンを既存のGamepadButtonに保存し、複数選択モードで追加したボタンをAdditionalButtons配列に保存します。配列はアプリごとに独立しています。BackButtonMapperが実ボタンと両背面ボタンの出力を1回の入力レポートにまとめます。画面テストでは言語切り替え、アプリの切り替え、片側の解除、単一ボタンやキーボードへの変更も検証します。

### アプリの自動切り替え

Profiles.cs で最前面の実行ファイルを照合し、入力変換と切り替え時のキー解除を行います。ProfileEditor.cs で保存前の編集内容を管理します。従来の settings.json は共通設定として読み込めます。Profiles には各アプリの実行ファイルのフルパスと独立した割り当てを保存します。

Windows上で .\.build\ProtocolTests.exe --foreground-check を実行すると、最前面のアプリを取得して模擬入力を検証します。実際のキー送信、設定保存、ドライバー操作は行いません。

## ライセンス

アプリはMIT。第三者ライセンスとlibusbの対応ソースは`licenses/`、
依存DLLの取得元・SHA-256は`dependencies.json`に記載しています。
