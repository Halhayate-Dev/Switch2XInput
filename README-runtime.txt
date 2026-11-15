Switch2XInput Tray 0.5.2 / Windows x64 / USB

必要なもの
Windows 10/11 64bit、.NET Framework 4.8、純正Switch 2 Pro 1台、USBデータケーブル、ViGEmBus。
ViGEmBusの配布元: https://github.com/nefarius/ViGEmBus/releases/tag/v1.22.0
このパッケージはViGEmBusを自動でインストールしません。

使い方
1. ZIPをフォルダーごと展開し、Switch2XInputTray.exeを開きます。
2. コントローラーをUSBで接続し、ゲームでは仮想Xbox 360を使います。
3. 設定画面を閉じてもトレイで変換を続けます。トレイをダブルクリックすると設定を開きます。
   完全な終了にはトレイメニュー、または設定画面の「アプリを終了」を使います。

機能
・コントローラー図はロゴを使わない独自のベクター描画です。
・A/B/X/Yの文字・位置の変換、スティックのデッドゾーン、USBの自動再接続。
・GL/GRをXboxボタンまたはキーボードへ割り当て。Ctrl/Shift/Altを組み合わせられます。
・キー入力の確認、NumLockの状態表示と切り替え。
・Windowsサインイン時の通常／管理者起動、トレイでの自動起動。
  管理者権限のゲームへキーを送る場合は、このアプリも管理者として起動してください。
・日本語・英語。初回はWindowsの表示言語から選んで保存し、次回以降は保存した言語を使います。
  対応する翻訳がない場合は英語です。「起動・常駐」から表示言語を変更できます。
  翻訳ファイルの追加・編集はlocales/README.txtを参照してください。

Steamと併用する場合
「Steamとの併用」で設定を有効にし、プレイ中のゲームを終了してからSteamを再起動します。
現在のWindowsユーザーのSDL_HIDAPI_IGNORE_DEVICESに物理プロコンの除外を設定します。
Steam以外のSDL対応アプリにも影響します。他の機器の除外は保持します。
HidHideも使う場合は、このEXEを許可アプリに登録し、物理プロコンを隠してください。
仮想Xboxは表示したままにします。このアプリはHidHideを自動設定しません。
アプリを移動したら自動起動の登録とHidHideの許可パスを確認し直してください。

保存するファイル
settings.json: 初回起動時に生成する設定。GL/GRは初期状態では割り当てなしです。
Switch2XInput.log: 接続・停止・エラーのログ。
%LOCALAPPDATA%/Switch2XInputTray/steam-compatibility.json: Steam併用設定の復元用情報。
更新時はお使いのsettings.jsonを残してください。nativeとlocalesもEXEと一緒に配置してください。

対応範囲
Bluetooth、振動、ジャイロ、NFC、音声、Capture/Cの割り当ては未対応です。
ViGEmBusは開発終了済みです。将来のWindows対応には保守が必要です。

ライセンス
本アプリはMIT。USBプロトコルはSDLを参考に実装しています。
libusbはLGPL-2.1、ViGEmClientはMIT。LICENSE.txtとlicenses/を参照してください。
libusbの対応ソースもlicenses/に同梱しています。
