using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using ASH.Core.Model;
using ASH.Core.Settings;

namespace ASH.Plugin.Ui;

/// <summary>Form for &lt;drawing folder&gt;\ash.settings.tsv plus this PC's server address (ash.user.tsv, as AGVSERVER saves it).
/// OK checks every field with SettingsFile.Parse, the rules the file is read with, and saves both files; Cancel writes nothing. Touches no ZWCAD type.</summary>
public sealed class SettingsDialog : Form
{
    private const string ServerKey = "ServerUrl";

    // Wide = label and a box across the row; Short = box in the first half; Left/Right = two short boxes in one row
    private enum Slot { Wide, Short, Left, Right }

    // key (as in the file), label, tooltip, slot, unit shown inside the box on the right, text shown while empty; a null key starts a section
    private static readonly (string? Key, string Label, string Hint, Slot Slot, string Unit, string Cue)[] Fields =
    {
        (null, "모델 · AutoMod", "", Slot.Wide, "", ""),
        ("ModelName", "모델 이름", "도면 폴더에 <이름>.arc(모델 파일)와 <이름>.dir(빌드 결과)을 만듭니다. 공백 없이", Slot.Short, "", ""),
        ("AmHome", "AutoMod 설치 폴더", @"bin\am264.exe가 있는 폴더. 이 PC에 없으면 모델 파일만 만들고 빌드는 서버가 합니다", Slot.Wide, "", ""),
        ("Units", "AutoMod 거리 단위", "모델 안의 거리 단위. 보통 Meters", Slot.Short, "", ""),
        (null, "도면 좌표", "", Slot.Wide, "", ""),
        ("Scale", "도면 단위 → m 배율", "도면 1단위가 몇 m인지. mm 도면 0.001, m 도면 1", Slot.Short, "", ""),
        ("OriginX", "원점 X", "이 도면 좌표(도면 단위)가 모델의 (0, 0)이 됩니다", Slot.Left, "", ""),
        ("OriginY", "원점 Y", "이 도면 좌표(도면 단위)가 모델의 (0, 0)이 됩니다", Slot.Right, "", ""),
        ("ArrowSize", "방향표 길이", "경로 방향 화살표 크기. 방향표 크기·전체 갱신 때 모두 반영, 그 전에는 새로 그리거나 바꾼 경로부터", Slot.Left, "m", ""),
        ("JoinGap", "경로 자동 연결", "그린 경로 끝이 이 거리 안이면 붙임. 0 = 끔", Slot.Right, "m", ""),
        (null, "교통제어 자동 생성", "", Slot.Wide, "", ""),
        ("VehicleLength", "차량 길이", "block 크기·합치기 판단에 씁니다", Slot.Left, "m", ""),
        ("VehicleWidth", "차량 폭", "block을 경로 양옆으로 폭/2 + 안전 거리만큼 넓힙니다", Slot.Right, "m", ""),
        ("SafetyGap", "안전 거리", "차량끼리 두는 여유", Slot.Left, "m", ""),
        ("ClaimDist", "점유 거리", "빈칸 = 안전 거리. 교통 CP를 block 앞 이 거리에 둡니다", Slot.Right, "m", "안전 거리"),
        ("BlockReach", "block 길이", "빈칸 = 교차 차량이 비켜 갈 만큼만(자동)", Slot.Left, "m", "자동"),
        ("CpSpacing", "CP 간격", "일정 간격 CP 생성용(지금은 쓰지 않음)", Slot.Right, "m", ""),
        (null, "차량 그룹", "", Slot.Wide, "", ""),
        ("Groups", "그룹", "읽기 전용. 엑셀(input.xlsx)의 AGV_Groups가 대신합니다. 엑셀 없이 내보낼 때만 쓰며, 고치려면 텍스트로 여세요", Slot.Wide, "", ""),
        (null, "서버", "", Slot.Wide, "", ""),
        (ServerKey, "서버 주소", "예: http://server:8082. 서버로 보내기·업데이트 확인에 씁니다. 빈칸 = 설정 안 함", Slot.Wide, "", ""),
    };

    private readonly string _path;
    private readonly string _url;
    private readonly Dictionary<string, Control> _boxes = new Dictionary<string, Control>();
    private readonly ToolTip _tip = new ToolTip { AutoPopDelay = 20000 };

    public SettingsDialog(string path, ProjectSettings current, string serverUrl)
    {
        _path = path;
        _url = serverUrl;
        Text = "ASH 설정";
        Font = Theme.Base;
        ForeColor = Theme.Text;
        BackColor = Theme.Panel;
        Theme.ScaleToDpi(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 770); // 96 dpi; the form scrolls, FitHeight below only keeps it on the screen

        var values = SettingsFile.Lines(current).Select(l => l.Split(new[] { '\t' }, 2)).ToDictionary(a => a[0], a => a[1]);
        values[ServerKey] = serverUrl;

        // the table is as tall as its rows and a panel around it scrolls: a scrolling table gave its last row all the height left over (thousands of
        // empty pixels to scroll through). Docked to the top, the table takes the panel's width without the scroll bar, so no horizontal one appears.
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 4, BackColor = Theme.Panel, Padding = new Padding(24, 0, 24, 16) };
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Panel };
        scroll.Controls.Add(table);
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // as wide as the longest label, whatever the font size
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        int row = 0;
        foreach (var (key, label, hint, slot, unit, cue) in Fields)
        {
            if (key == null)
            {
                var sec = DialogUi.Section(label);
                table.Controls.Add(sec, 0, row++);
                table.SetColumnSpan(sec, 4);
                continue;
            }
            // the file key too: Parse's error messages name it
            var tip = key + (hint.Length > 0 ? " · " + hint : "");
            Control box;
            if (key == "Units")
            {
                var combo = DialogUi.Combo(true);
                combo.Items.AddRange(new object[] { "Meters", "Feet" });
                combo.Text = values[key];
                box = combo;
            }
            else box = new InputBox(unit, cue) { Text = values[key], ReadOnly = key == "Groups" };
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            if (slot == Slot.Left) box.Margin = new Padding(0, box.Margin.Top, 24, box.Margin.Bottom); // gap to the right-hand label
            _boxes[key] = box;
            int col = slot == Slot.Right ? 2 : 0;
            var lab = DialogUi.Field(label);
            table.Controls.Add(lab, col, row);
            table.Controls.Add(box, col + 1, row);
            if (slot == Slot.Wide) table.SetColumnSpan(box, 3);
            if (slot != Slot.Left) row++;
            _tip.SetToolTip(lab, tip);
            _tip.SetToolTip(box, tip);
            if (box is InputBox ib) _tip.SetToolTip(ib.Inner, tip);
        }

        var ok = new DialogButton("확인", true);
        var cancel = new DialogButton("취소", false) { DialogResult = DialogResult.Cancel };
        ok.Click += (o, e) => Save();
        var text = new DialogButton("텍스트로 열기", false);
        _tip.SetToolTip(text, "메모장으로 엽니다. 이 창에서 바꾼 값은 저장하지 않습니다.\n" + path);
        text.Click += (o, e) =>
        {
            try { Process.Start("notepad.exe", "\"" + _path + "\""); Close(); }
            catch (System.ComponentModel.Win32Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        AcceptButton = ok;
        CancelButton = cancel;
        Controls.Add(scroll); // Fill first, then the bottom bar docks before it
        Controls.Add(DialogUi.Bar(text, cancel, ok));
        Theme.FitHeight(this, null);
    }

    private void Save()
    {
        try
        {
            var s = SettingsFile.Parse(_boxes.Where(kv => kv.Key != ServerKey).Select(kv => kv.Key + "\t" + kv.Value.Text.Trim()));
            if (!ModelBuilder.IsValidModelName(s.ModelName)) throw new FormatException($"모델 이름 '{s.ModelName}'은(는) 폴더 이름으로 쓸 수 없습니다(공백, / \\ :, .. 없이).");
            if (s.Units.Length == 0) throw new FormatException("AutoMod 거리 단위를 고르세요(보통 Meters).");
            var url = _boxes[ServerKey].Text.Trim();
            if (url.Length > 0 && !UserSettings.TryNormalizeUrl(url, out url)) throw new FormatException("서버 주소는 http:// 또는 https://로 시작해야 합니다(예: http://server:8082).");
            SettingsFile.Save(s, _path);
            // only a changed address is written: an unchanged one may come from the machine-wide file and should keep following it
            if (url != _url) (UserSettings.Load() with { ServerUrl = url }).Save();
            DialogResult = DialogResult.OK;
        }
        catch (FormatException ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            var bad = _boxes.FirstOrDefault(kv => ex.Message.Contains(" " + kv.Key + " ")).Value;
            (bad is InputBox ib ? ib.Inner : bad)?.Focus();
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            MessageBox.Show(this, "저장하지 못했습니다: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
