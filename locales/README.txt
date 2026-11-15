Switch2XInput 0.5.1 — 言語ファイル / Language files

日本語
「起動・常駐」→「表示言語」で選択し、「設定を保存」で反映します。
既存のボタン割り当てや自動起動設定はそのままです。
編集したファイルは「言語ファイルを再読み込み」で反映できます。
この操作では、画面の未保存設定も保持します。変換中はキーを解除して接続し直します。

翻訳を追加するには en-US.json を fr-FR.json などへコピーしてください。
languageCode をファイル名と同じ fr-FR に、displayName を Français などに変更し、
strings 内の値を翻訳します。キー名・schemaVersion: 1 は変更しないでください。
UTF-8 の正しいJSONで保存してください。末尾の余分なカンマやコメントは使えません。
{0}、{1} などの置換用番号をすべて残してください。語順は変えられます。
改行は \n、引用符は \" と記述します。文字としての波括弧は {{ と }} を使います。
製品名、物理ボタン名、保存される割り当てIDは言語と独立です。
欠落・不正な翻訳は本体内蔵の英語に補完されます。不備は Switch2XInput.log に記録します。
言語ファイル全体が不正な場合や見つからない場合も、英語で起動できます。
WindowsやSteam自身が表示するメッセージは、それぞれの言語設定に従います。
初回はWindowsの表示言語から選び、結果をsettings.jsonに保存します。未対応言語は英語です。
保存済みの言語を優先します。Languageが未指定の旧設定も初回自動選択の対象です。

English
The first launch selects a translation for your Windows display language and
saves the choice. Later launches respect the saved language. Unsupported
languages fall back to English. Existing settings without Language also detect
once; saved choices and controller preferences are preserved.
Choose a language in Startup & preferences > Display language, then save.
To add a language, copy en-US.json to a matching language-code filename,
for example fr-FR.json. Set languageCode to fr-FR and displayName to Français.
Translate values under strings; keep the keys and schemaVersion: 1 unchanged.
Save valid UTF-8 JSON without comments or trailing commas. Preserve all numbered
placeholders such as {0} and {1}; you may reorder them. Use \n for newlines,
\" for quotes, and {{ / }} for literal braces. Do not insert XAML markup.
Use Reload language files to pick up edits/new files, then select and save.
Reloading preserves unsaved settings and briefly reconnects active conversion
after releasing held keys. Button assignments and startup registration are preserved.
Missing or invalid strings fall back to embedded English. Invalid/unavailable
packs also fall back to English. Diagnostics are written to Switch2XInput.log.
Windows/Steam-provided messages follow their own language settings.
