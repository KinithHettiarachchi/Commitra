namespace Commitra
{
    partial class FrmMain
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            btnStartWebServer = new Button();
            label1 = new Label();
            txtSVNURL = new TextBox();
            label2 = new Label();
            txtWebPort = new TextBox();
            SuspendLayout();
            // 
            // btnStartWebServer
            // 
            btnStartWebServer.Font = new Font("Segoe UI", 14.25F, FontStyle.Regular, GraphicsUnit.Point, 0);
            btnStartWebServer.Location = new Point(223, 102);
            btnStartWebServer.Name = "btnStartWebServer";
            btnStartWebServer.Size = new Size(195, 48);
            btnStartWebServer.TabIndex = 0;
            btnStartWebServer.Text = "Start Web Server";
            btnStartWebServer.UseVisualStyleBackColor = true;
            btnStartWebServer.Click += this.btnStartWebServer_Click;
            // 
            // label1
            // 
            label1.AutoSize = true;
            label1.Font = new Font("Segoe UI", 14.25F, FontStyle.Regular, GraphicsUnit.Point, 0);
            label1.Location = new Point(12, 19);
            label1.Name = "label1";
            label1.Size = new Size(86, 25);
            label1.TabIndex = 1;
            label1.Text = "SVN URL";
            // 
            // txtSVNURL
            // 
            txtSVNURL.Font = new Font("Segoe UI", 14.25F, FontStyle.Regular, GraphicsUnit.Point, 0);
            txtSVNURL.Location = new Point(12, 56);
            txtSVNURL.Name = "txtSVNURL";
            txtSVNURL.Size = new Size(294, 33);
            txtSVNURL.TabIndex = 2;
            txtSVNURL.Text = "svn://svnserver";
            // 
            // label2
            // 
            label2.AutoSize = true;
            label2.Font = new Font("Segoe UI", 14.25F, FontStyle.Regular, GraphicsUnit.Point, 0);
            label2.Location = new Point(329, 19);
            label2.Name = "label2";
            label2.Size = new Size(89, 25);
            label2.TabIndex = 3;
            label2.Text = "Web Port";
            // 
            // txtWebPort
            // 
            txtWebPort.Font = new Font("Segoe UI", 14.25F, FontStyle.Regular, GraphicsUnit.Point, 0);
            txtWebPort.Location = new Point(329, 56);
            txtWebPort.Name = "txtWebPort";
            txtWebPort.Size = new Size(89, 33);
            txtWebPort.TabIndex = 4;
            txtWebPort.Text = "8090";
            // 
            // FrmMain
            // 
            AutoScaleDimensions = new SizeF(7F, 15F);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(433, 162);
            Controls.Add(txtWebPort);
            Controls.Add(label2);
            Controls.Add(txtSVNURL);
            Controls.Add(label1);
            Controls.Add(btnStartWebServer);
            MaximizeBox = false;
            Name = "FrmMain";
            StartPosition = FormStartPosition.CenterScreen;
            Text = "Commitra";
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private Button btnStartWebServer;
        private Label label1;
        private TextBox txtSVNURL;
        private Label label2;
        private TextBox txtWebPort;
    }
}
