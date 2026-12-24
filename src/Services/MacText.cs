// JPEmu Renamer - SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace JPEmuRenamer.Services;

/// <summary>
/// Windows 版と同じ文言を、Mac の言い方に直す（exe → アプリ、ごみ箱 → ゴミ箱、Alt → Option など）。
/// 文言の表そのものは Windows 版と同じにしておき、違うところだけをここに書く
/// </summary>
public static class MacText
{
    // Mac 版だけの文言（@ で始まるものはマニュアル用）
    private static readonly Dictionary<string, Dictionary<string, string>> Own = new()
    {
        ["ja"] = new()
        {
            ["Yes"] = "はい",
            ["No"] = "いいえ",
            ["EditCut"] = "カット",
            ["EditCopy"] = "コピー",
            ["EditPaste"] = "ペースト",
            ["CopyReport"] = "動作の記録をコピー",
            ["ReportCopied"] = "動作の記録をコピーしました。メールやメモに貼り付けて使えます。自動でどこかに送ることはありません。",
            ["@Folder"] = "設定フォルダは、ふつう `~/Library/Application Support/JPEmuRenamer/data` です（Finder で `Shift+⌘+G` を押し、この場所を貼り付けると開けます）。アプリと同じフォルダに `data` という名前のフォルダを作っておくと、そちらに保存するので、フォルダごと外付けドライブに入れて持ち運べます。保存先は「プレイ設定」で変えられます。",
            ["@Fn"] = "Mac のキーボードで `F1`〜`F12` を使うときは、`fn`（地球儀のキー）を押しながら押してください。`F11` は macOS の「デスクトップを表示」に使われることがあるので、その場合は `Option+Enter` で全画面を切り替えてください。",
        },
        ["en"] = new()
        {
            ["Yes"] = "Yes",
            ["No"] = "No",
            ["EditCut"] = "Cut",
            ["EditCopy"] = "Copy",
            ["EditPaste"] = "Paste",
            ["CopyReport"] = "Copy diagnostic log",
            ["ReportCopied"] = "The diagnostic log has been copied. Paste it into an email or a note. Nothing is sent automatically.",
            ["@Folder"] = "The settings folder is normally `~/Library/Application Support/JPEmuRenamer/data` (in Finder, press `Shift+⌘+G` and paste this path to open it). If you create a folder named `data` next to the app, it is used instead, so you can carry everything on an external drive. Locations can be changed in \"Play settings\".",
            ["@Fn"] = "On a Mac keyboard, hold `fn` (the globe key) while pressing `F1`–`F12`. macOS may use `F11` for \"Show Desktop\"; in that case use `Option+Enter` to switch to full screen.",
        },
        ["zh"] = new()
        {
            ["Yes"] = "是",
            ["No"] = "否",
            ["EditCut"] = "剪切",
            ["EditCopy"] = "拷贝",
            ["EditPaste"] = "粘贴",
            ["CopyReport"] = "拷贝运行记录",
            ["ReportCopied"] = "已拷贝运行记录，可粘贴到邮件或备忘录中。不会自动发送到任何地方。",
            ["@Folder"] = "设置文件夹通常是 `~/Library/Application Support/JPEmuRenamer/data`（在访达中按 `Shift+⌘+G` 并粘贴此路径即可打开）。如果在应用旁边新建名为 `data` 的文件夹，则会改为保存在那里，可以把整个文件夹放进移动硬盘随身携带。保存位置可以在“游玩设置”中更改。",
            ["@Fn"] = "在 Mac 键盘上使用 `F1`～`F12` 时，请按住 `fn`（地球仪键）再按。macOS 可能把 `F11` 用于“显示桌面”，这时请用 `Option+Enter` 切换全屏。",
        },
        ["zh-Hant"] = new()
        {
            ["Yes"] = "是",
            ["No"] = "否",
            ["EditCut"] = "剪下",
            ["EditCopy"] = "拷貝",
            ["EditPaste"] = "貼上",
            ["CopyReport"] = "拷貝執行記錄",
            ["ReportCopied"] = "已拷貝執行記錄，可貼到郵件或備忘錄中。不會自動傳送到任何地方。",
            ["@Folder"] = "設定資料夾通常是 `~/Library/Application Support/JPEmuRenamer/data`（在 Finder 按 `Shift+⌘+G` 並貼上此路徑即可開啟）。若在 app 旁建立名為 `data` 的資料夾，就會改存到那裡，可以把整個資料夾放進外接硬碟帶著走。儲存位置可在「遊玩設定」中變更。",
            ["@Fn"] = "在 Mac 鍵盤上使用 `F1`～`F12` 時，請按住 `fn`（地球儀鍵）再按。macOS 可能將 `F11` 用於「顯示桌面」，此時請用 `Option+Enter` 切換全螢幕。",
        },
        ["ko"] = new()
        {
            ["Yes"] = "예",
            ["No"] = "아니요",
            ["EditCut"] = "잘라내기",
            ["EditCopy"] = "복사",
            ["EditPaste"] = "붙여넣기",
            ["CopyReport"] = "동작 기록 복사",
            ["ReportCopied"] = "동작 기록을 복사했습니다. 메일이나 메모에 붙여넣어 사용하세요. 자동으로 전송되는 일은 없습니다.",
            ["@Folder"] = "설정 폴더는 보통 `~/Library/Application Support/JPEmuRenamer/data`입니다(Finder에서 `Shift+⌘+G`를 누르고 이 경로를 붙여넣으면 열립니다). 앱과 같은 폴더에 `data`라는 폴더를 만들어 두면 그곳에 저장하므로, 폴더째 외장 드라이브에 넣어 가지고 다닐 수 있습니다. 저장 위치는 \"플레이 설정\"에서 바꿀 수 있습니다.",
            ["@Fn"] = "Mac 키보드에서 `F1`~`F12`를 쓸 때는 `fn`(지구본 키)을 누른 채 누르세요. macOS가 `F11`을 \"데스크탑 보기\"에 쓰는 경우에는 `Option+Enter`로 전체 화면을 전환하세요.",
        },
        ["fr"] = new()
        {
            ["Yes"] = "Oui",
            ["No"] = "Non",
            ["EditCut"] = "Couper",
            ["EditCopy"] = "Copier",
            ["EditPaste"] = "Coller",
            ["CopyReport"] = "Copier le journal de diagnostic",
            ["ReportCopied"] = "Le journal a été copié. Collez-le dans un e-mail ou une note. Rien n’est envoyé automatiquement.",
            ["@Folder"] = "Le dossier des paramètres est normalement `~/Library/Application Support/JPEmuRenamer/data` (dans le Finder, appuyez sur `Maj+⌘+G` et collez ce chemin pour l’ouvrir). Si vous créez un dossier nommé `data` à côté de l’app, il est utilisé à la place : vous pouvez alors tout emporter sur un disque externe. Les dossiers se modifient dans « Paramètres de jeu ».",
            ["@Fn"] = "Sur un clavier Mac, maintenez `fn` (touche globe) en appuyant sur `F1` à `F12`. macOS peut utiliser `F11` pour « Afficher le bureau » ; dans ce cas, utilisez `Option+Entrée` pour le plein écran.",
        },
        ["it"] = new()
        {
            ["Yes"] = "Sì",
            ["No"] = "No",
            ["EditCut"] = "Taglia",
            ["EditCopy"] = "Copia",
            ["EditPaste"] = "Incolla",
            ["CopyReport"] = "Copia registro di diagnostica",
            ["ReportCopied"] = "Il registro è stato copiato. Incollalo in un’e-mail o in una nota. Non viene inviato nulla automaticamente.",
            ["@Folder"] = "La cartella delle impostazioni è normalmente `~/Library/Application Support/JPEmuRenamer/data` (nel Finder premi `Maiusc+⌘+G` e incolla questo percorso per aprirla). Se crei una cartella chiamata `data` accanto all’app, viene usata quella, così puoi portare tutto su un disco esterno. I percorsi si cambiano in \"Impostazioni di gioco\".",
            ["@Fn"] = "Sulla tastiera del Mac tieni premuto `fn` (il tasto del globo) mentre premi `F1`–`F12`. macOS può usare `F11` per \"Mostra Scrivania\": in tal caso usa `Option+Invio` per lo schermo intero.",
        },
        ["es"] = new()
        {
            ["Yes"] = "Sí",
            ["No"] = "No",
            ["EditCut"] = "Cortar",
            ["EditCopy"] = "Copiar",
            ["EditPaste"] = "Pegar",
            ["CopyReport"] = "Copiar registro de diagnóstico",
            ["ReportCopied"] = "Se ha copiado el registro. Pégalo en un correo o una nota. No se envía nada automáticamente.",
            ["@Folder"] = "La carpeta de ajustes es normalmente `~/Library/Application Support/JPEmuRenamer/data` (en el Finder, pulsa `Mayús+⌘+G` y pega esta ruta para abrirla). Si creas una carpeta llamada `data` junto a la app, se usará esa, así que puedes llevarlo todo en un disco externo. Las ubicaciones se cambian en \"Ajustes de juego\".",
            ["@Fn"] = "En un teclado Mac, mantén pulsada `fn` (la tecla del globo) al pulsar `F1`–`F12`. macOS puede usar `F11` para \"Mostrar escritorio\"; en ese caso usa `Option+Intro` para la pantalla completa.",
        },
        ["pt"] = new()
        {
            ["Yes"] = "Sim",
            ["No"] = "Não",
            ["EditCut"] = "Recortar",
            ["EditCopy"] = "Copiar",
            ["EditPaste"] = "Colar",
            ["CopyReport"] = "Copiar registro de diagnóstico",
            ["ReportCopied"] = "O registro foi copiado. Cole-o em um e-mail ou nota. Nada é enviado automaticamente.",
            ["@Folder"] = "A pasta de configurações normalmente é `~/Library/Application Support/JPEmuRenamer/data` (no Finder, pressione `Shift+⌘+G` e cole este caminho para abri-la). Se você criar uma pasta chamada `data` ao lado do app, ela será usada no lugar, então dá para levar tudo em um disco externo. Os locais podem ser alterados em \"Configurações de jogo\".",
            ["@Fn"] = "No teclado do Mac, segure `fn` (a tecla do globo) ao pressionar `F1`–`F12`. O macOS pode usar `F11` para \"Mostrar Mesa\"; nesse caso, use `Option+Enter` para a tela cheia.",
        },
        ["ru"] = new()
        {
            ["Yes"] = "Да",
            ["No"] = "Нет",
            ["EditCut"] = "Вырезать",
            ["EditCopy"] = "Копировать",
            ["EditPaste"] = "Вставить",
            ["CopyReport"] = "Копировать журнал работы",
            ["ReportCopied"] = "Журнал скопирован. Вставьте его в письмо или заметку. Автоматически ничего не отправляется.",
            ["@Folder"] = "Папка настроек обычно находится в `~/Library/Application Support/JPEmuRenamer/data` (в Finder нажмите `Shift+⌘+G` и вставьте этот путь, чтобы открыть её). Если рядом с приложением создать папку `data`, настройки будут храниться в ней, и всё можно носить на внешнем диске. Расположение меняется в «Настройках игры».",
            ["@Fn"] = "На клавиатуре Mac удерживайте `fn` (клавиша с глобусом), нажимая `F1`–`F12`. macOS может использовать `F11` для показа рабочего стола — тогда переключайте полный экран сочетанием `Option+Enter`.",
        },
        ["de"] = new()
        {
            ["Yes"] = "Ja",
            ["No"] = "Nein",
            ["EditCut"] = "Ausschneiden",
            ["EditCopy"] = "Kopieren",
            ["EditPaste"] = "Einsetzen",
            ["CopyReport"] = "Diagnoseprotokoll kopieren",
            ["ReportCopied"] = "Das Protokoll wurde kopiert. Füge es in eine E-Mail oder Notiz ein. Es wird nichts automatisch gesendet.",
            ["@Folder"] = "Der Einstellungsordner ist normalerweise `~/Library/Application Support/JPEmuRenamer/data` (im Finder `Umschalt+⌘+G` drücken und diesen Pfad einfügen, um ihn zu öffnen). Wenn du neben der App einen Ordner namens `data` anlegst, wird stattdessen dieser verwendet, sodass du alles auf einem externen Laufwerk mitnehmen kannst. Die Orte lassen sich in den „Spieleinstellungen“ ändern.",
            ["@Fn"] = "Auf einer Mac-Tastatur hältst du `fn` (die Globus-Taste) gedrückt, während du `F1`–`F12` drückst. macOS verwendet `F11` eventuell für „Schreibtisch anzeigen“; nutze dann `Option+Enter` für den Vollbildmodus.",
        },
        ["pl"] = new()
        {
            ["Yes"] = "Tak",
            ["No"] = "Nie",
            ["EditCut"] = "Wytnij",
            ["EditCopy"] = "Kopiuj",
            ["EditPaste"] = "Wklej",
            ["CopyReport"] = "Kopiuj dziennik diagnostyczny",
            ["ReportCopied"] = "Dziennik został skopiowany. Wklej go do e-maila lub notatki. Nic nie jest wysyłane automatycznie.",
            ["@Folder"] = "Folder ustawień to zwykle `~/Library/Application Support/JPEmuRenamer/data` (w Finderze naciśnij `Shift+⌘+G` i wklej tę ścieżkę, aby go otworzyć). Jeśli obok aplikacji utworzysz folder o nazwie `data`, zostanie użyty zamiast niego, więc wszystko można nosić na dysku zewnętrznym. Lokalizacje zmienisz w „Ustawieniach gry”.",
            ["@Fn"] = "Na klawiaturze Maca przytrzymaj `fn` (klawisz z globusem), naciskając `F1`–`F12`. macOS może używać `F11` do pokazywania biurka — wtedy przełączaj pełny ekran skrótem `Option+Enter`.",
        },
        ["tr"] = new()
        {
            ["Yes"] = "Evet",
            ["No"] = "Hayır",
            ["EditCut"] = "Kes",
            ["EditCopy"] = "Kopyala",
            ["EditPaste"] = "Yapıştır",
            ["CopyReport"] = "Tanılama kaydını kopyala",
            ["ReportCopied"] = "Kayıt kopyalandı. Bir e-postaya veya nota yapıştırabilirsiniz. Hiçbir şey otomatik olarak gönderilmez.",
            ["@Folder"] = "Ayarlar klasörü normalde `~/Library/Application Support/JPEmuRenamer/data` konumundadır (Finder'da `Shift+⌘+G` tuşlarına basıp bu yolu yapıştırarak açabilirsiniz). Uygulamanın yanında `data` adlı bir klasör oluşturursanız onun yerine bu klasör kullanılır; böylece her şeyi harici bir diskte taşıyabilirsiniz. Konumlar \"Oyun ayarları\"ndan değiştirilebilir.",
            ["@Fn"] = "Mac klavyesinde `F1`–`F12` tuşlarına basarken `fn` (küre tuşu) tuşunu basılı tutun. macOS `F11` tuşunu \"Masaüstünü Göster\" için kullanabilir; bu durumda tam ekran için `Option+Enter` kullanın.",
        },
        ["id"] = new()
        {
            ["Yes"] = "Ya",
            ["No"] = "Tidak",
            ["EditCut"] = "Potong",
            ["EditCopy"] = "Salin",
            ["EditPaste"] = "Tempel",
            ["CopyReport"] = "Salin log diagnostik",
            ["ReportCopied"] = "Log telah disalin. Tempelkan ke email atau catatan. Tidak ada yang dikirim secara otomatis.",
            ["@Folder"] = "Folder pengaturan biasanya ada di `~/Library/Application Support/JPEmuRenamer/data` (di Finder, tekan `Shift+⌘+G` lalu tempel jalur ini untuk membukanya). Jika Anda membuat folder bernama `data` di sebelah aplikasi, folder itulah yang dipakai, jadi semuanya bisa dibawa di drive eksternal. Lokasi bisa diubah di \"Pengaturan permainan\".",
            ["@Fn"] = "Di keyboard Mac, tahan `fn` (tombol globe) saat menekan `F1`–`F12`. macOS mungkin memakai `F11` untuk menampilkan desktop; jika begitu, gunakan `Option+Enter` untuk layar penuh.",
        },
        ["vi"] = new()
        {
            ["Yes"] = "Có",
            ["No"] = "Không",
            ["EditCut"] = "Cắt",
            ["EditCopy"] = "Sao chép",
            ["EditPaste"] = "Dán",
            ["CopyReport"] = "Sao chép nhật ký chẩn đoán",
            ["ReportCopied"] = "Đã sao chép nhật ký. Hãy dán vào email hoặc ghi chú. Không có gì được gửi tự động.",
            ["@Folder"] = "Thư mục cài đặt thường là `~/Library/Application Support/JPEmuRenamer/data` (trong Finder, nhấn `Shift+⌘+G` rồi dán đường dẫn này để mở). Nếu bạn tạo thư mục tên `data` cạnh ứng dụng thì ứng dụng sẽ dùng thư mục đó, nên có thể mang tất cả trong ổ đĩa ngoài. Có thể đổi vị trí trong \"Cài đặt chơi\".",
            ["@Fn"] = "Trên bàn phím Mac, hãy giữ `fn` (phím quả địa cầu) khi nhấn `F1`–`F12`. macOS có thể dùng `F11` để hiện màn hình nền; khi đó hãy dùng `Option+Enter` để chuyển toàn màn hình.",
        },
        ["th"] = new()
        {
            ["Yes"] = "ใช่",
            ["No"] = "ไม่ใช่",
            ["EditCut"] = "ตัด",
            ["EditCopy"] = "คัดลอก",
            ["EditPaste"] = "วาง",
            ["CopyReport"] = "คัดลอกบันทึกการทำงาน",
            ["ReportCopied"] = "คัดลอกบันทึกแล้ว นำไปวางในอีเมลหรือโน้ตได้ จะไม่มีการส่งข้อมูลโดยอัตโนมัติ",
            ["@Folder"] = "โฟลเดอร์การตั้งค่าปกติคือ `~/Library/Application Support/JPEmuRenamer/data` (ใน Finder กด `Shift+⌘+G` แล้ววางตำแหน่งนี้เพื่อเปิด) ถ้าสร้างโฟลเดอร์ชื่อ `data` ไว้ข้างแอป จะใช้โฟลเดอร์นั้นแทน จึงพกทั้งหมดไปในไดรฟ์ภายนอกได้ เปลี่ยนตำแหน่งได้ใน \"ตั้งค่าการเล่น\"",
            ["@Fn"] = "บนแป้นพิมพ์ Mac ให้กด `fn` (ปุ่มลูกโลก) ค้างไว้ขณะกด `F1`–`F12` macOS อาจใช้ `F11` เพื่อแสดงเดสก์ท็อป ในกรณีนั้นให้ใช้ `Option+Enter` เพื่อสลับเต็มจอ",
        },
    };

    private static readonly Dictionary<string, (string from, string to)[]> Words = new()
    {
        ["ja"] = new[] { ("外部exeの", "外部エミュレーターの"), ("外部exe（エミュレーター）", "外部エミュレーター"), ("（外部exe）", "（外部エミュレーター）"), ("外部exe", "外部エミュレーター"), ("@exe@", "アプリ"), ("アクセスを許可する", "許可"), ("USB メモリ", "外付けドライブ"), ("USBメモリ", "外付けドライブ"), ("ごみ箱", "ゴミ箱") },
        ["en"] = new[] { (" (emulator exe)", ""), ("Emulator exe", "Emulator"), ("emulator exe", "emulator"), ("external exe", "external emulator"), ("@exe@", "app"), ("Recycle Bin", "Trash"), ("Allow access", "Allow") },
        ["zh"] = new[] { ("@exe@", "应用"), ("回收站", "废纸篓") },
        ["zh-Hant"] = new[] { ("@exe@", "app"), ("資源回收筒", "垃圾桶") },
        ["ko"] = new[] { ("@exe@와", "앱과"), ("@exe@", "앱") },
        ["fr"] = new[] { ("exe externe", "émulateur externe"), ("@exe@", "app") },
        ["it"] = new[] { ("exe esterno", "emulatore esterno"), ("@exe@", "app"), ("Se Windows Firewall", "Se il firewall di macOS") },
        ["es"] = new[] { ("exe externo", "emulador externo"), ("del exe", "de la app"), ("el exe", "la app"), ("@exe@", "app") },
        ["pt"] = new[] { ("exe externo", "emulador externo"), ("@exe@", "app") },
        ["ru"] = new[] { ("внешний exe", "внешний эмулятор"), ("@exe@", "приложения") },
        ["de"] = new[] { ("externe exe", "externen Emulator"), ("@exe@", "App"), ("Strg", "⌘") },
        ["pl"] = new[] { ("zewnętrzny exe", "zewnętrzny emulator"), ("pliku exe", "aplikacji"), ("@exe@", "aplikacji") },
        ["tr"] = new[] { ("harici exe", "harici emülatör"), ("exe'nin", "uygulamanın"), ("exe'ye", "uygulamaya"), ("@exe@", "uygulama"), ("Geri Dönüşüm Kutusu'na", "Çöp Sepeti'ne"), ("Geri Dönüşüm Kutusu", "Çöp Sepeti") },
        ["id"] = new[] { ("exe eksternal", "emulator eksternal"), ("@exe@", "aplikasi"), ("Recycle Bin", "Tong Sampah") },
        ["vi"] = new[] { ("exe ngoài", "trình giả lập ngoài"), ("tệp exe", "ứng dụng"), ("@exe@", "ứng dụng") },
        ["th"] = new[] { ("exe ภายนอก", "อีมูเลเตอร์ภายนอก"), ("@exe@", "แอป"), ("ถังรีไซเคิล", "ถังขยะ") },
    };

    private static readonly Regex AltKey = new(@"(?<![A-Za-z])Alt(?![A-Za-z])", RegexOptions.Compiled);
    private static readonly Regex Bracket = new(@"\s*[(（]exe[)）]", RegexOptions.Compiled);
    private static readonly Regex Exe = new(@"(?<![A-Za-z.])exe(?![A-Za-z])", RegexOptions.Compiled);
    private static readonly Regex PathSeparator = new(@"(?<=[\w}])\\(?=\w)", RegexOptions.Compiled);
    private static readonly Regex PadApi = new(@"\s*[(（](XInput|DirectInput)[)）]", RegexOptions.Compiled);

    private static string Convert(string lang, string s)
    {
        s = Bracket.Replace(s, "");
        foreach (var (from, to) in Words[lang])
            s = from == "@exe@" ? Exe.Replace(s, to) : s.Replace(from, to);
        // 文の始めの小文字を大文字に戻す
        if (lang == "tr" && s.StartsWith("uygulama")) s = "U" + s[1..];
        if (lang == "tr") s = s.Replace("Alt ile", "Option ile"); // ほかの Alt は「下の」という意味
        else s = AltKey.Replace(s, "Option");
        return s.Replace("Alt+", "Option+").Replace("Alt＋", "Option＋");
    }

    /// <summary>画面の文言の表を Mac の言い方に直す</summary>
    public static Dictionary<string, string> Apply(string lang, Dictionary<string, string> table)
    {
        var made = new Dictionary<string, string>(table.Count + 8);
        foreach (var (k, v) in table)
        {
            var s = Convert(lang, v).Replace("Windows", "macOS");
            if (k is "ScaleHint" or "Footer") s = s.Replace("Ctrl", "⌘");
            if (k == "SampleRate") s = Regex.Replace(s, @"\s*[(（].*[)）]", "");
            made[k] = s;
        }
        foreach (var (k, v) in Own[lang]) if (k[0] != '@') made[k] = v;
        return made;
    }

    /// <summary>マニュアルを Mac の言い方に直す</summary>
    public static string Help(string lang, string text)
    {
        if (!Own.ContainsKey(lang)) lang = "en";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        int lastKey = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            var s = lines[i];
            // 保存する場所の説明は、書き方がまったく違うので差し替える
            if (s.Contains("%APPDATA%")) { lines[i] = Own[lang]["@Folder"]; continue; }
            // 音の出力方式（WASAPI の共有・排他）は Mac に無い
            if (s.Contains("WASAPI")) s = Regex.Replace(s, @"(、|，|, | )[^、，,|()（）]*[(（]WASAPI[^)）]*[)）]", "");
            s = PadApi.Replace(PathSeparator.Replace(Convert(lang, s), "/"), "");
            // 「Windows で使えない文字」は、ほかの PC とやり取りするための説明なのでそのまま
            if (!s.StartsWith("#")) s = s.Replace("Windows", "macOS");
            if (s.StartsWith("|") && s.Contains("`F1`")) lastKey = i;
            lines[i] = s;
        }
        if (lastKey >= 0)
        {
            while (lastKey + 1 < lines.Count && lines[lastKey + 1].StartsWith("|")) lastKey++;
            lines.InsertRange(lastKey + 1, new[] { "", "> " + Own[lang]["@Fn"] });
        }
        return string.Join("\n", lines);
    }
}
