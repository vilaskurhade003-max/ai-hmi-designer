using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Collections;
using System.Collections.Generic;
using System.Xml;

namespace TiaV21AiImporter
{
    static class Program
    {
        [STAThread] static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    public class MainForm : Form
    {
        TextBox xmlPath = new TextBox();
        TextBox deviceName = new TextBox();
        TextBox hmiName = new TextBox();
        TextBox screenName = new TextBox();
        Label status = new Label();
        object portal, target;
        string api;
        public MainForm()
        {
            Text = "TIA Portal V21 - AI Screen Importer";
            Width = 700; Height = 430; StartPosition = FormStartPosition.CenterScreen;
            var info = new Label { Left=20, Top=15, Width=620, Height=42, Text="Keep TIA Portal V21 open with your project. This helper imports the selected HMI XML screen." };
            Controls.Add(info);
            AddLabel("TIA XML file",20,75); xmlPath.SetBounds(20,98,510,28); Controls.Add(xmlPath);
            var browse = new Button { Text="Browse...", Left=540,Top=96,Width=95,Height=30 }; browse.Click += (s,e)=>BrowseXml(); Controls.Add(browse);
            AddLabel("PC station device name",20,145); deviceName.SetBounds(230,142,180,26); deviceName.Text="PC-System_1"; Controls.Add(deviceName);
            AddLabel("HMI device item name",20,185); hmiName.SetBounds(230,182,180,26); hmiName.Text="HMI_RT_1"; Controls.Add(hmiName);
            AddLabel("Screen name (Import / Export)",20,225); screenName.SetBounds(230,222,220,26); screenName.Text="AI_Screen_02"; Controls.Add(screenName);
            var connect = new Button { Text="1. Connect to open TIA project", Left=20,Top=265,Width=250,Height=38 }; connect.Click += (s,e)=>Connect(); Controls.Add(connect);
            var import = new Button { Text="2. Import XML Screen", Left=285,Top=265,Width=220,Height=38 }; import.Click += (s,e)=>ImportScreen(); Controls.Add(import);
            var export = new Button { Text="3. Export Sample Screen XML", Left=515,Top=265,Width=165,Height=38 }; export.Click += (s,e)=>ExportScreen(); Controls.Add(export);
            status.SetBounds(20,315,645,55); status.Text="Status: Waiting. No project changes have been made."; Controls.Add(status);
            var foot = new Label { Left=20,Top=375,Width=650,Height=35,Text="Enter the exact existing TIA screen name above to export it, or use it as the new name when importing. Export does not modify the project." }; Controls.Add(foot);
        }
        void AddLabel(string t,int x,int y){ Controls.Add(new Label{Text=t,Left=x,Top=y+3,Width=205,Height=22}); }
        void BrowseXml(){ using(var d=new OpenFileDialog{Filter="TIA HMI XML (*.xml)|*.xml",Title="Select exported TIA V21 screen XML"}) if(d.ShowDialog()==DialogResult.OK) xmlPath.Text=d.FileName; }
        void Log(string t){ status.Text="Status: "+t; }
        void LoadApi()
        {
            api=@"C:\Program Files\Siemens\Automation\Portal V21";
            string[] dirs={Path.Combine(api,"PublicAPI","V21","net48"),Path.Combine(api,"Bin","PublicAPI")};
            foreach(var dir in dirs) if(Directory.Exists(dir))
                foreach(var f in Directory.GetFiles(dir,"Siemens.Engineering*.dll"))
                    try{ Assembly.LoadFrom(f); }catch{}
            if(!AppDomain.CurrentDomain.GetAssemblies().Any(a=>a.GetType("Siemens.Engineering.TiaPortal",false)!=null))
                throw new Exception("TIA Openness assemblies not found. Check that TIA Portal V21 is installed.");
        }
        object Prop(object o,string n){var p=o.GetType().GetProperty(n); if(p==null) throw new Exception("Property not found: "+n); return p.GetValue(o);}
        object First(object seq){foreach(var x in (IEnumerable)seq)return x;return null;}
        void Connect()
        {
            try{
                LoadApi();
                var tiaType=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Siemens.Engineering.TiaPortal",false)).First(t=>t!=null);
                var processes=tiaType.GetMethod("GetProcesses",BindingFlags.Public|BindingFlags.Static).Invoke(null,null);
                var proc=First(processes); if(proc==null) throw new Exception("No TIA Portal process found. Open your project first.");
                portal=proc.GetType().GetMethod("Attach",Type.EmptyTypes).Invoke(proc,null);
                var projects=Prop(portal,"Projects"); var project=First(projects);
                if(project==null) throw new Exception("No open project found.");
                var devices=Prop(project,"Devices"); object pc=null;
                foreach(var d in (IEnumerable)devices) if(String.Equals(Prop(d,"Name") as string,deviceName.Text,StringComparison.OrdinalIgnoreCase)){pc=d;break;}
                if(pc==null) throw new Exception("PC station not found: "+deviceName.Text);
                object hmi=null; foreach(var d in (IEnumerable)Prop(pc,"DeviceItems")) if(String.Equals(Prop(d,"Name") as string,hmiName.Text,StringComparison.OrdinalIgnoreCase)){hmi=d;break;}
                if(hmi==null) throw new Exception("HMI device item not found: "+hmiName.Text);
                var iface=hmi.GetType().GetInterfaces().FirstOrDefault(i=>i.FullName=="Siemens.Engineering.IEngineeringServiceProvider");
                if(iface==null) throw new Exception("HMI service provider interface not found.");
                var gm=iface.GetMethods().First(m=>m.Name=="GetService"&&m.IsGenericMethod);
                var sc=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Siemens.Engineering.HW.Features.SoftwareContainer",false)).First(t=>t!=null);
                var container=gm.MakeGenericMethod(sc).Invoke(hmi,null); target=Prop(container,"Software");
                if(target==null || !target.GetType().FullName.Contains("HmiTarget")) throw new Exception("Selected item is not an HMI target.");
                Log("Connected to "+Prop(project,"Name")+". HMI target ready.");
            }catch(Exception ex){Log(ex.GetBaseException().Message); }
        }
        int MakeObjectNamesUnique(string sourcePath, string outputPath)
        {
            var doc = new XmlDocument();
            doc.PreserveWhitespace = true;
            doc.Load(sourcePath);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int changed = 0;
            var nodes = doc.SelectNodes("//*[local-name()='ObjectName']");
            if(nodes != null)
            {
                foreach(XmlNode node in nodes)
                {
                    var original = (node.InnerText ?? "").Trim();
                    if(original.Length == 0) continue;
                    if(used.Add(original)) continue;
                    int suffix = 2;
                    string candidate;
                    do { candidate = original + "_AI_" + suffix++; } while(!used.Add(candidate));
                    node.InnerText = candidate;
                    changed++;
                }
            }
            doc.Save(outputPath);
            return changed;
        }
        void ExportScreen()
        {
            try
            {
                if(target==null) throw new Exception("Connect to TIA first.");
                string requested = screenName.Text.Trim();
                if(requested.Length==0) throw new Exception("Enter the exact TIA screen name in the Screen name field.");
                var folder = Prop(target,"ScreenFolder");
                var screens = Prop(folder,"Screens");
                object screen = null;
                foreach(var item in (IEnumerable)screens)
                    if(String.Equals(Convert.ToString(Prop(item,"Name")),requested,StringComparison.OrdinalIgnoreCase)){screen=item;break;}
                if(screen==null) throw new Exception("Screen not found: "+requested+". Check the exact name in TIA Portal.");
                using(var dialog = new SaveFileDialog { Filter="TIA HMI Screen XML (*.xml)|*.xml", FileName=requested+".xml", Title="Export TIA V21 sample screen" })
                {
                    if(dialog.ShowDialog(this)!=DialogResult.OK) return;
                    var method=screen.GetType().GetMethods().FirstOrDefault(m=>m.Name=="Export" && m.GetParameters().Length==2 && m.GetParameters()[0].ParameterType==typeof(FileInfo));
                    if(method==null) throw new Exception("TIA Screen Export(FileInfo, ExportOptions) API method was not found.");
                    var optionType=method.GetParameters()[1].ParameterType;
                    var withDefaults=Enum.Parse(optionType,"WithDefaults");
                    method.Invoke(screen,new object[]{new FileInfo(dialog.FileName),withDefaults});
                    if(!File.Exists(dialog.FileName)) throw new Exception("TIA export completed without creating the XML file.");
                    var size=new FileInfo(dialog.FileName).Length;
                    Log("Exported "+requested+" successfully. XML size: "+size+" bytes. TIA project was not modified.");
                    MessageBox.Show("Sample screen exported successfully:\n"+dialog.FileName+"\n\nAttach this XML here so the native Lamp and I/O Field structures can be added safely.", "Export finished",MessageBoxButtons.OK,MessageBoxIcon.Information);
                }
            }
            catch(Exception ex){Log(ex.GetBaseException().Message);}
        }

        void ImportScreen()
        {
            string tempXml = null;
            try{
                if(target==null) throw new Exception("Connect to TIA first.");
                if(!File.Exists(xmlPath.Text)) throw new Exception("Select a valid XML file first.");
                tempXml = Path.Combine(Path.GetTempPath(), "TIA_AI_Unique_" + Guid.NewGuid().ToString("N") + ".xml");
                int renamed = MakeObjectNamesUnique(xmlPath.Text, tempXml);
                var doc = new XmlDocument(); doc.Load(tempXml);
                var screenNode = doc.SelectSingleNode("/Document/Hmi.Screen.Screen");
                if(screenNode==null) throw new Exception("The selected XML does not contain an HMI screen.");
                var nameNode = screenNode.SelectSingleNode("AttributeList/Name");
                var numberNode = screenNode.SelectSingleNode("AttributeList/Number");
                if(nameNode==null || numberNode==null) throw new Exception("Screen Name or Number is missing from XML.");
                string requestedName = new string(screenName.Text.Trim().Where(ch=>Char.IsLetterOrDigit(ch)||ch=='_'||ch=='-').ToArray());
                if(requestedName.Length==0) throw new Exception("Enter a valid new screen name.");
                nameNode.InnerText = requestedName;
                var screenFolder=Prop(target,"ScreenFolder"); var screens=Prop(screenFolder,"Screens");
                int maxNumber=0;
                int existingCount=0;
                foreach(var existing in (IEnumerable)screens){
                    existingCount++;
                    try {
                        object value=null;
                        var gm=existing.GetType().GetMethod("GetAttribute",new Type[]{typeof(string)});
                        if(gm!=null) value=gm.Invoke(existing,new object[]{ "Number" });
                        if(value==null) {
                            var np=existing.GetType().GetProperty("Number");
                            if(np!=null) value=np.GetValue(existing);
                        }
                        int n;
                        if(Int32.TryParse(Convert.ToString(value),out n) && n>maxNumber) maxNumber=n;
                    } catch {}
                }
                // Some TIA V21 screen wrappers do not expose Number through GetAttribute.
                // Never fall back to 1 when screens already exist: that can collide with an
                // existing screen number and destabilize the import. Use collection count.
                if(maxNumber < existingCount) maxNumber=existingCount;
                numberNode.InnerText = (maxNumber+1).ToString();
                doc.Save(tempXml);
                var import= screens.GetType().GetMethods().FirstOrDefault(m=>m.Name=="Import"&&m.GetParameters().Length==2&&m.GetParameters()[0].ParameterType==typeof(FileInfo));
                if(import==null) throw new Exception("TIA Screen Import API method was not found.");
                var enumType=import.GetParameters()[1].ParameterType;
                var none=Enum.Parse(enumType,"None");
                import.Invoke(screens,new object[]{new FileInfo(tempXml),none});
                Log("Imported screen: "+requestedName+". Screen number: "+numberNode.InnerText+". Duplicate ObjectName values renamed: "+renamed+". Review before compiling or downloading.");
                MessageBox.Show("TIA import command completed. New screen: "+requestedName+". Screen number: "+numberNode.InnerText+".", "Import finished",MessageBoxButtons.OK,MessageBoxIcon.Information);
            }catch(Exception ex){Log(ex.GetBaseException().Message);}
            finally { try { if(tempXml!=null && File.Exists(tempXml)) File.Delete(tempXml); } catch {} }
        }
    }
}