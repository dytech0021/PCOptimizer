# Abre o app de verdade e mexe na barra de brilho com o mouse, medindo se a
# barra acompanha o ponteiro e se o escurecimento acompanha a barra.
# Roda no Windows PowerShell (UI Automation). Não precisa de monitor com DDC/CI:
# a máquina de teste usa o brilho por software.
param([Parameter(Mandatory)][string]$Exe, [string]$Label = 'app')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class W {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte sc, uint f, UIntPtr e);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetLayeredWindowAttributes(IntPtr h, out uint k, out byte a, out uint f);
  [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint p);
  public static int Alpha() {
    IntPtr h = FindWindow(null, "PCOptimizerDimOverlay");
    if (h == IntPtr.Zero || !IsWindowVisible(h)) return 0;
    uint k, f; byte a; return GetLayeredWindowAttributes(h, out k, out a, out f) ? a : -1;
  }
  public static void Down() { mouse_event(2,0,0,0,UIntPtr.Zero); }
  public static void Up()   { mouse_event(4,0,0,0,UIntPtr.Zero); }
}
'@
[void][W]::SetProcessDPIAware(); [void][W]::timeBeginPeriod(1)
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function Cond($p, $v) { New-Object System.Windows.Automation.PropertyCondition($p, $v) }
$log = New-Object System.Collections.Generic.List[string]
function Say($m) { $log.Add($m); Write-Host $m }

# Sem internet para o app: versão antiga não abre o aviso de atualização.
New-NetFirewallRule -DisplayName "teste-$Label" -Direction Outbound -Program $Exe -Action Block | Out-Null
$p = Start-Process $Exe -PassThru
Start-Sleep 12
if ($p.HasExited) { throw "o app fechou sozinho (codigo $($p.ExitCode))" }

function Find-Brightness {
  foreach ($w in $AE::RootElement.FindAll($TS::Children, (Cond $AE::ProcessIdProperty $p.Id))) {
    if ($w.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty 'TxtPreset1Name'))) { return $w }
  }
}
$win = Find-Brightness
if (-not $win) {
  foreach ($k in 0x11,0x10,0x42) { [W]::keybd_event($k,0,0,[UIntPtr]::Zero) }
  foreach ($k in 0x42,0x10,0x11) { [W]::keybd_event($k,0,2,[UIntPtr]::Zero) }
  $t = [Diagnostics.Stopwatch]::StartNew()
  while (-not $win -and $t.Elapsed.TotalSeconds -lt 15) { Start-Sleep -Milliseconds 200; $win = Find-Brightness }
}
if (-not $win) { throw 'a janela de brilho nao abriu' }
Start-Sleep 3
$slider = $win.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty ([System.Windows.Automation.ControlType]::Slider)))
if (-not $slider) { throw 'nenhuma barra na janela' }
$thumb = $slider.FindFirst($TS::Descendants, (Cond $AE::ControlTypeProperty ([System.Windows.Automation.ControlType]::Thumb)))
$range = $slider.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
$r = $slider.Current.BoundingRectangle; $tw = $thumb.Current.BoundingRectangle.Width
$y = [int]($r.Y + $r.Height/2); $x0 = $r.X + $tw/2; $span = $r.Width - $tw
function X($pct) { [int]($x0 + $span*$pct/100) }
function ThumbPct { $b = $thumb.Current.BoundingRectangle; ($b.X + $b.Width/2 - $x0)/$span*100 }
function Want($v) { [Math]::Round((100-$v)/100*0.85*255) }

function Drag($from, $to, $name) {
  # 60 movimentos, um a cada ~10 ms; a cada 10 confere quanto a barra e o
  # escurecimento estao atras do ponteiro.
  $lagB = 0; $lagA = 0
  for ($i = 1; $i -le 60; $i++) {
    $pct = $from + ($to-$from)*$i/60
    [void][W]::SetCursorPos((X $pct), $y); Start-Sleep -Milliseconds 10
    if ($i % 10 -eq 0) {
      $v = $range.Current.Value; $a = [W]::Alpha()
      $lagB = [Math]::Max($lagB, [Math]::Abs($v-$pct))
      if ($a -ge 0) { $lagA = [Math]::Max($lagA, [Math]::Abs($a-(Want $v))/2.1675) }
    }
  }
  [W]::Up(); Start-Sleep -Milliseconds 500
  $v = $range.Current.Value
  Say ("{0}: atraso max barra {1:N1}% | atraso max brilho {2:N1}% | fim: ponteiro {3} barra {4:N1} botao {5:N1} alfa {6} (esperado {7})" -f `
       $name, $lagB, $lagA, $to, $v, (ThumbPct), [W]::Alpha(), (Want $v))
  if ([Math]::Abs($v-$to) -gt 2 -or [Math]::Abs((ThumbPct)-$v) -gt 2) { $script:bad += "$name (barra)" }
  if ([W]::Alpha() -ge 0 -and [Math]::Abs([W]::Alpha()-(Want $v)) -gt 3) { $script:bad += "$name (brilho)" }
}
$bad = @()
Say ("inicio: valor {0}" -f $range.Current.Value)

[void][W]::SetCursorPos((X (ThumbPct)), $y); Start-Sleep -Milliseconds 150
$ini = ThumbPct; [W]::Down(); Start-Sleep -Milliseconds 50; Drag $ini 30 'arrastar pelo botao'
$ini = ThumbPct; [void][W]::SetCursorPos((X $ini), $y); Start-Sleep -Milliseconds 150
[W]::Down(); Start-Sleep -Milliseconds 50; Drag $ini 85 'arrastar de volta'
[void][W]::SetCursorPos((X 50), $y); Start-Sleep -Milliseconds 150
[W]::Down(); Start-Sleep -Milliseconds 60
Say ("clique na barra em 50: valor {0:N1}" -f $range.Current.Value); Drag 50 20 'clicar e arrastar'

foreach ($n in 3,1,2) {
  $b = $win.FindFirst($TS::Descendants, (Cond $AE::AutomationIdProperty "TxtPreset${n}Name")).Current.BoundingRectangle
  [void][W]::SetCursorPos([int]($b.X+$b.Width/2), [int]($b.Y+$b.Height/2)); Start-Sleep -Milliseconds 100
  [W]::Down(); [W]::Up(); $s = @()
  $t = [Diagnostics.Stopwatch]::StartNew()
  while ($t.ElapsedMilliseconds -lt 700) { $s += ("{0}ms={1:N0}/a{2}" -f $t.ElapsedMilliseconds, $range.Current.Value, [W]::Alpha()); Start-Sleep -Milliseconds 40 }
  Say ("predefinicao ${n}: " + (($s | Select-Object -First 9) -join ' ') + " ... fim " + $s[-1])
}
$bmp = New-Object System.Drawing.Bitmap ([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Width), ([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Height)
[System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen(0,0,0,0,$bmp.Size); $bmp.Save("$PWD\tela-$Label.png")
Get-ChildItem "$env:LOCALAPPDATA\PCOptimizer\logs" -ErrorAction SilentlyContinue | Get-Content -Tail 25 | ForEach-Object { if ($_ -match 'ERRO|ERROR|WARN|Monitores:|Brilho') { Say "log: $_" } }
Stop-Process -Id $p.Id -Force
Write-Host ("::notice title=$Label::" + ($log -join '%0A'))
if ($bad.Count) { Write-Host ("::error title=$Label::falhou: " + ($bad -join ', ')); exit 1 }
