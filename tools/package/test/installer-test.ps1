# Thử bộ cài Windows trên máy dùng một lần (GitHub Actions, workflow installer-test). KHÔNG chạy trên máy đang dùng HAK: kịch bản tắt HAK.exe,
# gỡ và cài lại chương trình, tạo tài khoản Windows, xóa thư mục dữ liệu thử.
#   pwsh tools/package/test/installer-test.ps1 -Scenario fresh   -New HAK-Setup.exe
#   pwsh tools/package/test/installer-test.ps1 -Scenario upgrade -New HAK-Setup.exe -Old HAK-Setup-cu.exe
param([Parameter(Mandatory)][ValidateSet("fresh", "upgrade", "service")][string]$Scenario, [Parameter(Mandatory)][string]$New, [string]$Old, [string]$Out = "installer-test-out")

$ErrorActionPreference = "Stop"
if ($env:GITHUB_ACTIONS -ne "true") { throw "Chỉ chạy trên máy dùng một lần của GitHub Actions." }
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$New = (Resolve-Path $New).Path
if ($Old) { $Old = (Resolve-Path $Old).Path }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
$probe = Join-Path $PSScriptRoot "hak_probe.py"
$typer = Join-Path $PSScriptRoot "type-console.ps1"
$app = Join-Path $env:LOCALAPPDATA "Programs\HAK"
$hakHome = Join-Path $env:LOCALAPPDATA "HAK"
$location = Join-Path $hakHome "data-location.txt"
$live = "http://127.0.0.1:5080"
$trial = "http://127.0.0.1:5081"
$script:failed = @()
$script:passed = 0
if ((Test-Path $app) -or (Test-Path $hakHome)) { throw "Máy này đã có HAK; chỉ thử trên máy sạch." }

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class Win {
  delegate bool Each(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr p);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, Each f, IntPtr p);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, int m, IntPtr w, StringBuilder l, int f, int t, out IntPtr r);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  public class Node { public IntPtr Handle; public string Class; public string Text; }
  static Node Of(IntPtr h) { var c = new StringBuilder(256); GetClassName(h, c, 256); var t = new StringBuilder(4096); IntPtr r; SendMessageTimeout(h, 0x000D, (IntPtr)4096, t, 2, 1000, out r); return new Node { Handle = h, Class = c.ToString(), Text = t.ToString() }; }
  public static List<Node> Top() { var a = new List<Node>(); EnumWindows((h, p) => { if (IsWindowVisible(h)) a.Add(Of(h)); return true; }, IntPtr.Zero); return a; }
  public static List<Node> Children(IntPtr w) { var a = new List<Node>(); EnumChildWindows(w, (h, p) => { if (IsWindowVisible(h)) a.Add(Of(h)); return true; }, IntPtr.Zero); return a; }
  public static void SetText(IntPtr h, string s) { SendMessage(h, 0x000C, IntPtr.Zero, s); }
  public static void Click(IntPtr h) { PostMessage(h, 0x00F5, IntPtr.Zero, IntPtr.Zero); }
}
"@

function Step([string]$Name, [scriptblock]$Body) {
    Write-Host "::group::$Name"
    try { & $Body; $script:passed++; Write-Host "ĐẠT  $Name"; Write-Host "::endgroup::"; Add-Content $env:GITHUB_STEP_SUMMARY "- ✅ $Name" }
    catch { $script:failed += $Name; Shot "loi"; Write-Host "::endgroup::"; Write-Host "::error title=$Name::$($_.Exception.Message -replace "`r?`n", ' | ')"; Add-Content $env:GITHUB_STEP_SUMMARY "- ❌ $Name — $($_.Exception.Message -replace "`r?`n", ' ')" }
}
$script:shotNo = 0
function Shot([string]$Name) {
    $script:shotNo++
    try {
        $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
        $bmp = [Drawing.Bitmap]::new($b.Width, $b.Height)
        [Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size)
        $bmp.Save((Join-Path $Out ("{0}-{1:d2}-{2}.png" -f $Scenario, $script:shotNo, $Name)))
    } catch { Write-Host "Không chụp được màn hình: $($_.Exception.Message)" }
}
function Assert($Condition, [string]$Message) { if (-not $Condition) { throw $Message } }
# Biểu tượng gọi "HAK.exe --direct-ticket" trong một, hai giây rồi thoát: đợi nó xong mới đếm. Bản thứ hai thật thì không tự thoát.
function OnlyOne([int]$Seconds = 15) {
    $end = (Get-Date).AddSeconds($Seconds)
    do { $all = @(Get-CimInstance Win32_Process -Filter "Name='HAK.exe'"); if ($all.Count -eq 1) { return }; Start-Sleep 1 } while ((Get-Date) -lt $end)
    throw "Có $($all.Count) tiến trình HAK: $(($all | ForEach-Object { "$($_.ProcessId) $($_.CommandLine)" }) -join " || ")"
}
function Probe { & python $probe @args; if ($LASTEXITCODE) { throw "hak_probe $($args[0]) không đạt (xem chi tiết ở trên)" } }
function Up([string]$Url) { try { (Invoke-RestMethod "$Url/api/setup/status" -TimeoutSec 3 -NoProxy).environment } catch { $null } }
function WaitUp([string]$Url, [int]$Seconds = 120) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) { $e = Up $Url; if ($e) { return $e }; Start-Sleep 1 }
    throw "HAK không trả lời ở $Url sau $Seconds giây."
}
function StopHak { Get-Process HAK, msedge -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
function StartHak([string]$Cmd = "Chay HAK.cmd", [string]$Url = $live) { Start-Process -FilePath (Join-Path $app $Cmd) -WorkingDirectory $env:TEMP; WaitUp $Url | Out-Null }

# Bấm bộ cài / bộ gỡ như người dùng: điền thư mục dữ liệu nếu trang đó hiện ra, rồi Next / Install / Finish / Yes / OK. Trả về chữ trên từng trang.
function Drive([string]$Exe, [string]$DataDir, [string]$Name, [int]$Seconds = 300) {
    $process = Start-Process $Exe -PassThru
    $pages = @(); $last = ""; $idle = 0
    for ($i = 0; $i -lt $Seconds; $i++) {
        Start-Sleep 1
        $window = [Win]::Top() | Where-Object { $_.Class -eq "TWizardForm" -or ($_.Class -in "#32770", "TMessageForm", "TTaskDialogForm" -and $_.Text -match "HAK|WATER|Setup|Uninstall|Information") } | Sort-Object { $_.Class -eq "TWizardForm" } | Select-Object -First 1
        if (-not $window) { if ($process.HasExited -and -not (Get-Process "_unins*", "_iu*" -ErrorAction SilentlyContinue)) { $idle++; if ($idle -ge 3) { return , $pages } }; continue }
        $idle = 0
        $nodes = [Win]::Children($window.Handle)
        $text = (@($window.Text) + ($nodes | ForEach-Object Text) | Where-Object { $_ }) -join " | "
        $dataPage = $text -match "Thu muc luu du lieu"
        # Windows có thể chưa vẽ xong trang: chỉ đi tiếp khi ô nhập đã hiện và đọc lại đúng thư mục, nếu không bộ cài lấy thư mục mặc định.
        if ($dataPage -and $DataDir) {
            $edit = if ($text -match "KHONG bi xoa khi go") { $nodes | Where-Object Class -match "Edit" | Select-Object -First 1 }
            if (-not $edit) { continue }
            [Win]::SetText($edit.Handle, $DataDir)
            if (-not ([Win]::Children($window.Handle) | Where-Object { $_.Handle -eq $edit.Handle -and $_.Text -eq $DataDir })) { continue }
        }
        if ($text -ne $last) { $pages += $text; $last = $text; Write-Host "  trang: $($text -replace '\s+', ' ')"; Shot $Name }
        $button = $nodes | Where-Object { $_.Class -match "Button" -and $_.Text -match "^&?(Next|Install|Finish|Yes|OK)\b" } | Select-Object -First 1
        if ($button) { [Win]::Click($button.Handle) }
    }
    Shot "$Name-treo"
    throw "$Name không xong sau $Seconds giây; trang cuối: $last"
}
# Chạy ngầm; quá giờ nghĩa là có hộp thoại chờ bấm mà không ai thấy.
function Silent([string]$Exe, [int]$Seconds = 240, [string[]]$More = @()) {
    $process = Start-Process $Exe -ArgumentList (@("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=`"$(Join-Path $Out "$Scenario-$([IO.Path]::GetFileNameWithoutExtension($Exe))-$(Get-Random).log")`"") + $More) -PassThru
    for ($i = 0; $i -lt $Seconds; $i++) {
        if ($process.HasExited -and -not (Get-Process "_unins*", "_iu*" -ErrorAction SilentlyContinue)) { Assert ($process.ExitCode -eq 0) "$Exe trả mã $($process.ExitCode)"; return }
        Start-Sleep 1
    }
    Shot "treo"
    $stuck = [Win]::Top() | Where-Object Class -in "#32770", "TMessageForm" | ForEach-Object { $h = $_; [Win]::Children($h.Handle) | Where-Object { $_.Class -match "Button" } | Select-Object -First 1 | ForEach-Object { [Win]::Click($_.Handle) }; $h.Text }
    throw "$Exe chạy ngầm bị treo $Seconds giây (hộp thoại đang chờ: $($stuck -join ', '))."
}
function CheckProgram {
    $sums = Get-Content (Join-Path $app "SHA256SUMS.txt") -Encoding utf8 | ForEach-Object { , ($_ -split "  ", 2) }
    foreach ($s in $sums) { $f = Join-Path $app $s[1]; Assert (Test-Path -LiteralPath $f) "Thiếu tệp $($s[1])"; Assert ((Get-FileHash -LiteralPath $f).Hash -eq $s[0]) "Sai mã băm $($s[1])" }
    $extra = Get-ChildItem $app -Recurse -File | ForEach-Object { $_.FullName.Substring($app.Length + 1) } | Where-Object { $_ -notin ($sums | ForEach-Object { $_[1] }) -and $_ -notmatch "^unins|^SHA256SUMS" }
    Assert (-not $extra) "Còn sót $(@($extra).Count) tệp của bản cũ trong thư mục chương trình, ví dụ $(@($extra)[0])"
    Write-Host "$($sums.Count) tệp chương trình đúng mã băm."
}
function TypeInto([string]$Cmd, [string[]]$Lines, [int]$Seconds = 90) {
    $process = Start-Process cmd.exe -ArgumentList "/c `"`"$(Join-Path $app $Cmd)`"`"" -WorkingDirectory $env:TEMP -PassThru
    Start-Sleep 3
    foreach ($line in $Lines) { & pwsh -NoProfile -File $typer -ProcessId $process.Id -Text $line; if ($LASTEXITCODE) { throw "Không gõ được vào cửa sổ $Cmd" }; Start-Sleep 5; Shot "go-phim" }
    # Máy chậm: phím cuối gõ trước khi "Press any key" hiện ra thì bị bỏ, cửa sổ đợi mãi. Gõ lại cho tới khi cửa sổ đóng hoặc hết giờ.
    if ($Lines[-1] -eq "") {
        for ($waited = 0; $waited -lt $Seconds - 10 -and -not $process.WaitForExit(10000); $waited += 10) { & pwsh -NoProfile -File $typer -ProcessId $process.Id -Text "" }
    }
    if (-not $process.WaitForExit($Seconds * 1000)) { Shot "cmd-treo"; $process.Kill($true); throw "$Cmd không kết thúc" }
}

# Chạy lại đúng dòng đối chiếu của tệp .cmd để nhật ký có lời báo lỗi (cửa sổ cmd đã đóng).
function CompareOutput([string]$From, [string]$To) {
    $line = Get-Content (Join-Path $app "Doi thu muc du lieu.cmd") | Where-Object { $_ -match "function HashOf" }
    $command = [regex]::Match($line, '-Command "(.*)" <nul').Groups[1].Value
    $env:OLD = $From; $env:NEW = $To
    try { "$(powershell -NoProfile -Command $command 2>&1 | Out-String) mã $LASTEXITCODE" } finally { Remove-Item Env:OLD, Env:NEW }
}

if ($Scenario -eq "fresh") {
    $data = "C:\Dữ liệu HAK\Sổ sách"      # chữ có dấu và dấu cách: chị đặt tên thư mục như vậy là chuyện thường
    Step "Cài mới bằng giao diện, chọn thư mục dữ liệu có dấu tiếng Việt, bấm Finish thì HAK mở" {
        $pages = Drive $New $data "cai-moi"
        Assert ($pages -match "Thu muc luu du lieu") "Không thấy trang chọn thư mục dữ liệu"
        Assert ((WaitUp $live) -eq "Production") "HAK không chạy ở môi trường Production"
        Shot "sau-khi-cai"
    }
    Step "Dữ liệu nằm đúng thư mục đã chọn" { Assert (Test-Path -LiteralPath "$data\Production\hak.db") "Không có hak.db trong $data; data-location.txt = '$(Get-Content $location -Raw)'" }
    # Các bước sau vẫn chạy được khi bước trên hỏng.
    if (-not (Up $live)) { StopHak; [IO.File]::WriteAllText($location, "C:\HAK-DuLieu`r`n"); $data = "C:\HAK-DuLieu"; StartHak }
    Step "Mở trực tiếp: máy này được phép và HAK.exe ký được vé một lần" {
        Assert ((Invoke-RestMethod "$live/api/setup/status" -NoProxy).directAvailable) "Máy chủ báo không mở trực tiếp được"
        $env:Hak__DataRoot = $data; $env:Hak__Environment = "Production"
        try { $ticket = & (Join-Path $app "HAK.exe") --direct-ticket } finally { Remove-Item Env:Hak__DataRoot, Env:Hak__Environment }
        Assert ($ticket -match "^\d+\.[\w-]+\.[\w-]+$") "Vé không đúng dạng"
        Assert (Test-Path -LiteralPath "$data\Production\direct-access.key") "Không thấy tệp khóa trong thư mục dữ liệu"
        $body = @{ ticket = $ticket.Substring(0, $ticket.Length - 2) + "xx"; fullName = "Thu" } | ConvertTo-Json
        $code = (Invoke-WebRequest "$live/api/setup/direct" -Method Post -ContentType "application/json" -Body $body -SkipHttpErrorCheck -NoProxy).StatusCode
        Assert ($code -eq 401) "Vé sửa đổi phải bị từ chối, nhận mã $code"
    }
    Step "Tệp chương trình đủ và đúng mã băm; có biểu tượng Start Menu" {
        CheckProgram
        $menu = Get-ChildItem ([Environment]::GetFolderPath("Programs")) -Recurse | Where-Object Name -match "^WATER (ACCOUNTING OFFLINE )?ERP"
        Assert (@($menu).Count -ge 3) "Chỉ thấy $($menu.Count) biểu tượng"
    }
    Step "Giao diện mở được trong trình duyệt Edge" {
        $edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
        $dom = & $edge --headless --disable-gpu --no-first-run "--user-data-dir=$env:TEMP\edge-thu" --virtual-time-budget=15000 --dump-dom "$live/" 2>$null | Out-String
        Assert ($dom -match "Mở trực tiếp") "Trang không hiện hai cách mở ERP: $($dom.Substring(0, [Math]::Min(400, $dom.Length)))"
        & $edge --headless --disable-gpu --no-first-run "--user-data-dir=$env:TEMP\edge-thu" --virtual-time-budget=15000 --window-size=1280,800 "--screenshot=$(Join-Path $Out 'fresh-giao-dien.png')" "$live/" 2>$null | Out-Null
    }
    Step "Nhập liệu, ghi sổ, đính kèm ảnh, sao lưu ở sổ chính thức" { Probe seed --url $live --state "$Out\live.json"; Probe check --url $live --state "$Out\live.json"; Probe backup --url $live --state "$Out\live.json" }
    Step "Mở bản thử nghiệm song song, dữ liệu tách riêng" { StartHak "Chay HAK - thu nghiem.cmd" $trial; Assert ((Up $trial) -eq "Test") "Sai môi trường"; Probe seed --url $trial --state "$Out\trial.json"; Assert (Test-Path -LiteralPath "$data\Test\hak.db") "Dữ liệu thử không nằm trong $data" }
    Step "Cài lại cùng phiên bản khi HAK đang chạy: dữ liệu nguyên" {
        Silent $New; StopHak; CheckProgram
        StartHak; Probe check --url $live --state "$Out\live.json" --write
    }
    Step "Đổi thư mục dữ liệu bằng 'Doi thu muc du lieu.cmd'" {
        StopHak
        $moved = "C:\Nơi mới\HAK"
        TypeInto "Doi thu muc du lieu.cmd" @($moved, "")
        Assert (Test-Path -LiteralPath "$moved\Production\hak.db") "Dữ liệu không được chép sang $moved; data-location.txt = '$(Get-Content $location -Raw)'"
        Assert ((Get-Content $location -Raw).Trim() -eq $moved) "Đã chép nhưng không chuyển sang $moved; đối chiếu báo: $(CompareOutput $data $moved)"
        Rename-Item -LiteralPath $data "Số cũ không dùng"      # chắc chắn HAK đọc nơi mới
        $script:data = $moved
        StartHak; Probe check --url $live --state "$Out\live.json"
    }
    Step "Đổi thư mục dữ liệu: không chép khi HAK đang chạy, không ghi đè sổ sách có sẵn ở nơi mới" {
        $there = "C:\Dữ liệu HAK\Số cũ không dùng"
        $hash = { (Get-FileHash -LiteralPath "$there\Production\hak.db").Hash }
        $before = & $hash; $current = Get-Content $location -Raw
        TypeInto "Doi thu muc du lieu.cmd" @("")
        Assert ((Get-Content $location -Raw) -eq $current) "Đã đổi thư mục khi HAK đang chạy"
        StopHak
        TypeInto "Doi thu muc du lieu.cmd" @($there, "K", "")
        Assert (((Get-Content $location -Raw) -eq $current) -and ((& $hash) -eq $before)) "Trả lời không mà vẫn đổi"
        TypeInto "Doi thu muc du lieu.cmd" @($there, "C", "")
        Assert ((& $hash) -eq $before) "Sổ sách có sẵn ở nơi mới bị ghi đè"
        Assert ((Get-Content $location -Raw).Trim() -eq $there) "Không chuyển sang $there"
        [IO.File]::WriteAllText($location, $current)
        StartHak; Probe check --url $live --state "$Out\live.json"
    }
    Step "Khôi phục mật khẩu quản trị bằng tệp .cmd" {
        StopHak
        TypeInto "Khoi phuc mat khau quan tri.cmd" @("admin", "Mat-khau-moi-2026", "Mat-khau-moi-2026", "")
        $s = Get-Content "$Out\live.json" -Raw | ConvertFrom-Json; $s.passwords.admin = "Mat-khau-moi-2026"; $s | ConvertTo-Json -Depth 20 | Set-Content "$Out\live.json" -Encoding utf8
        StartHak; Probe check --url $live --state "$Out\live.json"
    }
    Step "Gỡ chương trình bằng giao diện khi HAK đang chạy: dữ liệu còn" {
        $pages = Drive (Join-Path $app "unins000.exe") "" "go"
        Assert ($pages -match "DU LIEU DUOC GIU NGUYEN") "Không thấy thông báo dữ liệu được giữ"
        Assert (-not (Test-Path (Join-Path $app "HAK.exe"))) "HAK.exe vẫn còn"
        Assert (-not (Get-Process HAK -ErrorAction SilentlyContinue)) "HAK vẫn chạy"
        Assert (Test-Path -LiteralPath "$data\Production\hak.db") "Mất hak.db"
    }
    Step "Cài lại sau khi gỡ: dữ liệu cũ dùng tiếp" { Silent $New; StartHak; Probe check --url $live --state "$Out\live.json" --write }
    Step "Gỡ ngầm không bị treo" { StopHak; Silent (Join-Path $app "unins000.exe") 60; Assert (Test-Path -LiteralPath "$data\Production\hak.db") "Mất hak.db" }
    Step "Tài khoản Windows thường (không quản trị), tên có dấu: cài và chạy được" {
        StopHak
        $name = "Kế toán Thúy"; $pw = "Hak!" + [Guid]::NewGuid().ToString("N").Substring(0, 20)
        $secure = ConvertTo-SecureString $pw -AsPlainText -Force
        New-LocalUser $name -Password $secure | Out-Null
        Add-LocalGroupMember -SID "S-1-5-32-545" -Member $name
        $cred = [pscredential]::new("$env:COMPUTERNAME\$name", $secure)
        $shared = "C:\hak-setup"; New-Item -ItemType Directory $shared | Out-Null; Copy-Item $New "$shared\HAK-Setup.exe"
        $local = "C:\Users\$name\AppData\Local"
        $as = @{ Credential = $cred; LoadUserProfile = $true; WorkingDirectory = $shared; PassThru = $true }
        (Start-Process cmd.exe -ArgumentList "/c exit" @as).WaitForExit(60000) | Out-Null      # đăng nhập lần đầu: Windows tạo hồ sơ
        # Start-Process truyền biến môi trường của người chạy kịch bản; đặt lại như khi người dùng tự đăng nhập.
        $as.Environment = @{ USERNAME = $name; USERPROFILE = "C:\Users\$name"; LOCALAPPDATA = $local; APPDATA = "C:\Users\$name\AppData\Roaming"; TEMP = "$local\Temp"; TMP = "$local\Temp" }
        $p = Start-Process "$shared\HAK-Setup.exe" -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=`"$local\Temp\hak-setup.log`"" @as
        if (-not $p.WaitForExit(240000)) { throw "Bộ cài treo" }
        Assert (Test-Path -LiteralPath "$local\Programs\HAK\HAK.exe") "Không cài được vào $local (mã $($p.ExitCode)); nhật ký: $((Get-Content -LiteralPath "$local\Temp\hak-setup.log" -Tail 8 -ErrorAction SilentlyContinue) -join ' / ')"
        Start-Process cmd.exe -ArgumentList "/c `"`"$local\Programs\HAK\Chay HAK.cmd`"`"" @as | Out-Null
        try { WaitUp $live | Out-Null } catch { throw "$($_.Exception.Message) data-location.txt = '$(Get-Content -LiteralPath "$local\HAK\data-location.txt" -Raw)'" }
        Assert (Test-Path -LiteralPath "$local\HAK\Production\hak.db") "Dữ liệu không nằm trong hồ sơ người dùng"
        Probe seed --url $live --state "$Out\user.json"; Probe check --url $live --state "$Out\user.json" --write
        StopHak
    }
}
elseif ($Scenario -eq "service") {
    $data = "C:\Dữ liệu HAK\Sổ sách"
    function Service { Get-CimInstance Win32_Service -Filter "Name='HakErp'" }
    function WaitNew([int]$OldId, [int]$Seconds = 120) {
        $end = (Get-Date).AddSeconds($Seconds)
        while ((Get-Date) -lt $end) { $id = (Service).ProcessId; if ($id -and $id -ne $OldId -and (Up $live)) { return $id }; Start-Sleep 1 }
        throw "Dịch vụ không tự chạy lại sau $Seconds giây; trạng thái: $((Service).State)"
    }
    function Admin {
        $pw = (Get-Content "$Out\live.json" -Raw | ConvertFrom-Json).passwords.admin
        $token = (Invoke-RestMethod "$live/api/auth/login" -Method Post -ContentType "application/json" -Body (@{ userName = "admin"; password = $pw } | ConvertTo-Json) -NoProxy).token
        @{ Authorization = "Bearer $token" }
    }
    # Ổ C: mặc định cho mọi tài khoản đọc thư mục mới: bỏ thừa hưởng để thấy đúng quyền do phần mềm cấp, như dữ liệu nằm trong hồ sơ người dùng.
    function OnlyMe([string]$Folder) { New-Item -ItemType Directory -Force $Folder | Out-Null; icacls $Folder /inheritance:r /grant:r "${env:USERNAME}:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" | Out-Null }
    Step "Cài mới, chọn chạy như dịch vụ Windows: dịch vụ tự lập sổ ở đúng thư mục đã chọn" {
        OnlyMe $data
        New-Item -ItemType Directory -Force $hakHome | Out-Null
        [IO.File]::WriteAllText($location, "$data`r`n")
        Silent $New 300 @("/TASKS=service")
        $s = Service
        Assert $s "Chưa có dịch vụ: $((Get-ChildItem $Out -Filter '*.log' | Get-Content | Select-String 'service-install' -Context 0,4) -join ' / ')"
        Write-Host "$($s.StartName) $($s.StartMode) $($s.State) $($s.PathName)"
        Assert ($s.StartMode -eq "Auto" -and $s.StartName -eq "NT SERVICE\HakErp") "Sai cách chạy: $($s.StartMode), $($s.StartName)"
        Assert ((WaitUp $live) -eq "Production") "Sai môi trường"
        Assert ((Get-Process -Id (Service).ProcessId).SessionId -eq 0) "Không chạy ở phiên dịch vụ"
        Assert (Test-Path -LiteralPath "$data\Production\hak.db") "Dữ liệu không nằm trong $data"
        Assert (-not (Get-ChildItem "C:\Windows\ServiceProfiles" -Recurse -Filter hak.db -ErrorAction SilentlyContinue)) "Dịch vụ lập sổ ở hồ sơ của tài khoản dịch vụ"
    }
    if (-not (Service)) { throw "Không có dịch vụ, các bước sau không có nghĩa." }
    Step "Nhập liệu, ghi sổ, ảnh đính kèm, sao lưu khi chạy như dịch vụ" { Probe seed --url $live --state "$Out\live.json"; Probe check --url $live --state "$Out\live.json"; Probe backup --url $live --state "$Out\live.json" }
    Step "Màn Quản trị báo đang chạy như dịch vụ" { $r = Invoke-RestMethod "$live/api/admin/remote-access" -Headers (Admin) -NoProxy; Assert ($r.runMode -eq "WindowsService") "runMode = $($r.runMode)" }
    Step "Bấm biểu tượng khi dịch vụ đang chạy: không mở bản thứ hai" {
        StartHak; Start-Sleep 5; OnlyOne
        $env:Hak__DataRoot = $data
        try { $text = & (Join-Path $app "HAK.exe") --urls http://127.0.0.1:5099 2>&1 | Out-String } finally { Remove-Item Env:Hak__DataRoot }
        Assert ($LASTEXITCODE -eq 4 -and $text -match "dịch vụ Windows") "Chạy tay phải bị từ chối: mã $LASTEXITCODE, $text"
    }
    Step "Dịch vụ dừng, bấm biểu tượng thì dịch vụ chạy lại chứ không mở cửa sổ" {
        sc.exe stop HakErp | Out-Null; (Get-Service HakErp).WaitForStatus("Stopped", "00:01:00")
        StartHak; Assert ((Service).State -eq "Running") "Dịch vụ không chạy"; OnlyOne
    }
    Step "Phần mềm bị tắt đột ngột: Windows tự mở lại" { $old = (Service).ProcessId; Stop-Process -Id $old -Force; WaitNew $old | Out-Null; Probe check --url $live --state "$Out\live.json" --write }
    Step "Chứng chỉ HTTPS mã hóa dùng được dưới tài khoản dịch vụ; lưu thiết lập xong dịch vụ tự khởi động lại" {
        $c = New-SelfSignedCertificate -DnsName "erp.thu.vn" -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy Exportable
        Export-PfxCertificate $c "$Out\thu.pfx" -Password (ConvertTo-SecureString "Thu-2026" -AsPlainText -Force) | Out-Null
        $h = Admin
        Invoke-RestMethod "$live/api/admin/remote-access/certificate" -Method Post -Headers $h -ContentType "application/json" -Body (@{ certificate = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$Out\thu.pfx")); password = "Thu-2026" } | ConvertTo-Json) -NoProxy | Out-Null
        Remove-Item "$Out\thu.pfx"
        $old = (Service).ProcessId
        $r = Invoke-RestMethod "$live/api/admin/remote-access" -Method Post -Headers $h -ContentType "application/json" -Body (@{ mode = "Lan"; address = "erp.thu.vn"; port = 8443; certificate = "File" } | ConvertTo-Json) -NoProxy
        Assert $r.restarts "Máy chủ không báo sẽ tự khởi động lại"
        WaitNew $old | Out-Null
        $status = curl.exe -s -k --noproxy "*" --resolve erp.thu.vn:8443:127.0.0.1 https://erp.thu.vn:8443/api/setup/status
        Assert ($status -match "Production") "HTTPS không trả lời: $status"
        $h = Admin; $old = (Service).ProcessId
        Invoke-RestMethod "$live/api/admin/remote-access" -Method Post -Headers $h -ContentType "application/json" -Body '{"mode":"Machine"}' -NoProxy | Out-Null
        WaitNew $old | Out-Null
    }
    Step "PostgreSQL chưa lên lúc bật máy: dịch vụ thử lại, không mở nhầm sổ SQLite; có lại thì tự chạy" {
        $file = "$data\Production\database.json"
        sc.exe stop HakErp | Out-Null; (Get-Service HakErp).WaitForStatus("Stopped", "00:01:00")
        [IO.File]::WriteAllText($file, '{"Provider":"PostgreSQL","Host":"127.0.0.1","Port":59999,"Database":"hak","UserName":"x"}')
        sc.exe start HakErp | Out-Null; Start-Sleep 25
        Assert (-not (Up $live)) "Phần mềm mở ra dù không có PostgreSQL"
        $log = Get-WinEvent -FilterHashtable @{ LogName = "Application"; StartTime = (Get-Date).AddMinutes(-3) } | Where-Object Message -match "PostgreSQL 127.0.0.1:59999"
        Assert $log "Event Viewer không có lý do"
        Remove-Item $file
        WaitNew 0 150 | Out-Null; Probe check --url $live --state "$Out\live.json"
    }
    Step "Đổi thư mục dữ liệu bị từ chối khi còn dịch vụ" { $was = Get-Content $location -Raw; TypeInto "Doi thu muc du lieu.cmd" @(""); Assert ((Get-Content $location -Raw) -eq $was) "Đã đổi thư mục" }
    Step "Cài đè khi dịch vụ đang chạy: dịch vụ chạy lại bản mới, dữ liệu nguyên" { $old = (Service).ProcessId; Silent $New; WaitNew $old | Out-Null; CheckProgram; Probe check --url $live --state "$Out\live.json" --write }
    Step "Gỡ dịch vụ: mở bằng biểu tượng đọc được đúng sổ, khóa và ảnh do dịch vụ ghi" {
        & (Join-Path $app "HAK.exe") --service-remove | Write-Host
        Assert ($LASTEXITCODE -eq 0 -and -not (Service)) "Dịch vụ chưa gỡ"
        StartHak; Assert ((Get-Process HAK).SessionId -ne 0) "Vẫn chạy ở phiên dịch vụ"
        Probe check --url $live --state "$Out\live.json" --write
    }
    Step "Đang mở bằng cửa sổ thì không cài dịch vụ chồng lên" {
        $env:Hak__DataRoot = $data
        try { $text = & (Join-Path $app "HAK.exe") --service-install 2>&1 | Out-String } finally { Remove-Item Env:Hak__DataRoot }
        Assert ($LASTEXITCODE -ne 0 -and $text -match "Đóng cửa sổ" -and -not (Service)) "Phải từ chối: $text"
    }
    Step "Sổ đã dùng bằng biểu tượng, nay cài dịch vụ bằng tệp .cmd: cùng dữ liệu" {
        StopHak; TypeInto "Cai dich vu Windows.cmd" @("", "")
        Assert (Service) "Chưa có dịch vụ"; WaitUp $live | Out-Null; Probe check --url $live --state "$Out\live.json" --write
    }
    Step "Gỡ chương trình khi đang là dịch vụ: gỡ cả dịch vụ, dữ liệu còn" {
        Silent (Join-Path $app "unins000.exe") 120
        Assert (-not (Service)) "Dịch vụ còn sót"; Assert (-not (Test-Path (Join-Path $app "HAK.exe"))) "HAK.exe vẫn còn"
        Assert (Test-Path -LiteralPath "$data\Production\hak.db") "Mất hak.db"
    }
}
else {
    Assert $Old "Cần -Old"
    $data = $hakHome
    Step "Cài và chạy bản cũ, nhập dữ liệu" {
        $pages = Drive $Old "C:\HAK-DuLieu" "ban-cu"
        if ($pages -match "Thu muc luu du lieu") { $script:data = "C:\HAK-DuLieu" }
        WaitUp $live | Out-Null
        Assert (Test-Path "$data\Production\hak.db") "Không thấy dữ liệu bản cũ ở $data"
        Probe seed --url $live --state "$Out\live.json"
        StartHak "Chay HAK - thu nghiem.cmd" $trial
        Probe seed --url $trial --state "$Out\trial.json"
    }
    StopHak
    foreach ($e in "Production", "Test") { Probe snapshot --data "$data\$e" --out "$Out\$e.json" }
    StartHak
    Step "Cài đè bản mới bằng giao diện khi HAK đang mở (người dùng thử chọn thư mục dữ liệu khác nếu được hỏi)" {
        $pages = Drive $New "C:\HAK-NoiKhac" "cai-de"
        WaitUp $live | Out-Null
        Shot "sau-khi-cai-de"
        Assert (-not ($pages -match "Chon noi luu so sach")) "Bộ cài hỏi lại thư mục dữ liệu dù máy đã có sổ sách"
        CheckProgram
        $exe = (Get-Process HAK).Path; Assert ($exe -eq (Join-Path $app "HAK.exe")) "Đang chạy $exe"
    }
    Step "Sổ chính thức: đăng nhập và số liệu như trước khi cài đè" { Probe check --url $live --state "$Out\live.json" }
    Step "Bản thử nghiệm: số liệu như trước khi cài đè" { if (-not (Up $trial)) { StartHak "Chay HAK - thu nghiem.cmd" $trial }; Probe check --url $trial --state "$Out\trial.json" }
    Step "Bản sao lưu lập bằng bản cũ kiểm tra được bằng bản mới" { Probe backup --url $live --state "$Out\live.json" }
    StopHak
    foreach ($e in "Production", "Test") { Step "So từng dòng CSDL và từng tệp trước / sau khi cài đè ($e)" { Probe compare --data "$data\$e" --before "$Out\$e.json" } }
    Step "Ghi sổ tiếp được trên dữ liệu cũ; cài đè lần nữa vẫn nguyên" {
        StartHak; Probe check --url $live --state "$Out\live.json" --write
        Silent $New; StopHak; StartHak; Probe check --url $live --state "$Out\live.json"
    }
}
if ($Scenario -eq "service" -and (Get-Service HakErp -ErrorAction SilentlyContinue)) { sc.exe stop HakErp | Out-Null }
StopHak
Get-ChildItem $Out -Filter *.json | Remove-Item      # có mật khẩu thử; không đưa lên artifact
Write-Host "$($script:passed) bước đạt, $($script:failed.Count) bước không đạt."
if ($script:failed) { $script:failed | ForEach-Object { Write-Host "KHÔNG ĐẠT: $_" }; exit 1 }
