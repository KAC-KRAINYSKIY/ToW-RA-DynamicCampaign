using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ToWRearmedEditor;

namespace ToWDynamicCampaign
{
    public sealed class NewCampaignDialog : Form
    {
        private readonly TextBox _txtName = new TextBox();
        private readonly ComboBox _cmbFaction = new ComboBox();
        private readonly ComboBox _cmbDifficulty = new ComboBox();
        private readonly ComboBox _cmbOverlayMod = new ComboBox();

        public string CampaignName { get { return _txtName.Text.Trim(); } }
        public string PlayerFactionId { get { return _cmbFaction.SelectedIndex == 1 ? "GER" : "RUS"; } }
        public string EnemyFactionId { get { return _cmbFaction.SelectedIndex == 1 ? "RUS" : "GER"; } }
        public string Difficulty { get { return _cmbDifficulty.SelectedItem != null ? _cmbDifficulty.SelectedItem.ToString() : "Normal"; } }
        public string OverlayModName
        {
            get
            {
                string s = _cmbOverlayMod.SelectedItem as string;
                return (string.IsNullOrEmpty(s) || s.StartsWith("(")) ? string.Empty : s;
            }
        }

        public NewCampaignDialog(string gameRoot)
        {
            Text = Loc.T("ui.new_campaign.title");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(440, 275);
            Font = new Font("Microsoft YaHei UI", 9f);

            int y = 18;
            AddLabel(Loc.T("ui.new_campaign.lbl_name"), 18, y);
            _txtName.SetBounds(130, y - 3, 285, 24);
            _txtName.Text = Loc.T("msg.default_campaign_rus");
            Controls.Add(_txtName);

            y += 38;
            AddLabel(Loc.T("ui.new_campaign.lbl_theater"), 18, y);
            Label lblTheater = new Label { Text = Loc.T("ui.new_campaign.theater_text"), AutoSize = true, Left = 130, Top = y };
            Controls.Add(lblTheater);

            y += 36;
            AddLabel(Loc.T("ui.new_campaign.lbl_faction"), 18, y);
            _cmbFaction.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbFaction.SetBounds(130, y - 3, 285, 24);
            _cmbFaction.Items.Add(Loc.T("ui.new_campaign.faction_rus"));
            _cmbFaction.Items.Add(Loc.T("ui.new_campaign.faction_ger"));
            _cmbFaction.SelectedIndex = 0;
            _cmbFaction.SelectedIndexChanged += delegate
            {
                string defRus = Loc.T("msg.default_campaign_rus");
                string defGer = Loc.T("msg.default_campaign_ger");
                if (_txtName.Text == defRus || _txtName.Text == defGer || _txtName.Text.StartsWith("东线"))
                    _txtName.Text = _cmbFaction.SelectedIndex == 1 ? defGer : defRus;
            };
            Controls.Add(_cmbFaction);

            y += 38;
            AddLabel(Loc.T("ui.new_campaign.lbl_diff"), 18, y);
            _cmbDifficulty.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbDifficulty.SetBounds(130, y - 3, 285, 24);
            _cmbDifficulty.Items.AddRange(new object[] { "Easy", "Normal", "Hard" });
            _cmbDifficulty.SelectedIndex = 1;
            Controls.Add(_cmbDifficulty);

            y += 38;
            AddLabel(Loc.T("ui.new_campaign.lbl_overlay"), 18, y);
            _cmbOverlayMod.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbOverlayMod.SetBounds(130, y - 3, 285, 24);
            _cmbOverlayMod.Items.Add(Loc.T("ui.new_campaign.overlay_none"));
            foreach (string mod in ModWorkspace.ListLocalMods(gameRoot))
            {
                if (!string.Equals(mod, MissionAssembler.ModName, StringComparison.OrdinalIgnoreCase))
                    _cmbOverlayMod.Items.Add(mod);
            }
            _cmbOverlayMod.SelectedIndex = 0;
            Controls.Add(_cmbOverlayMod);

            y += 48;
            Button btnOk = new Button { Text = Loc.T("ui.new_campaign.btn_ok"), DialogResult = DialogResult.OK, Left = 225, Top = y, Width = 102, Height = 30 };
            Button btnCancel = new Button { Text = Loc.T("common.cancel"), DialogResult = DialogResult.Cancel, Left = 335, Top = y, Width = 80, Height = 30 };
            AcceptButton = btnOk;
            CancelButton = btnCancel;
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
        }

        private void AddLabel(string text, int x, int y)
        {
            Controls.Add(new Label { Text = text, AutoSize = true, Left = x, Top = y });
        }
    }
}
