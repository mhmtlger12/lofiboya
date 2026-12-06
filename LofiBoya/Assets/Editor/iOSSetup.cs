#if UNITY_IOS
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.iOS.Xcode;

namespace LofiBoya.EditorTools
{
    /// <summary>
    /// iOS derlemesinde Info.plist'e Fotoğraflar'a kaydetme izin açıklamasını ekler ve Photos çerçevesini bağlar.
    /// Çocuk resmini galeriye kaydederken sistem izin istemi düzgün çalışsın diye gereklidir.
    /// </summary>
    public class iOSSetup : IPostprocessBuildWithReport
    {
        public int callbackOrder => 100;

        public void OnPostprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.iOS) return;
            var plistPath = Path.Combine(report.summary.outputPath, "Info.plist");
            if (!File.Exists(plistPath)) return;
            var plist = new PlistDocument();
            plist.ReadFromFile(plistPath);
            plist.root.SetString("NSPhotoLibraryAddUsageDescription",
                "Çocuğunuzun tamamladığı boyamaları Fotoğraflar albümüne kaydetmek için kullanılır.");
            plist.WriteToFile(plistPath);

            // LofiBoyaNative.mm izin durumunu okumak için Photos çerçevesini kullanır
            var projPath = PBXProject.GetPBXProjectPath(report.summary.outputPath);
            if (!File.Exists(projPath)) return;
            var proj = new PBXProject();
            proj.ReadFromFile(projPath);
            proj.AddFrameworkToProject(proj.GetUnityFrameworkTargetGuid(), "Photos.framework", false);
            proj.WriteToFile(projPath);
        }
    }
}
#endif
