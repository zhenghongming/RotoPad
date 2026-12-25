using System;
using System.Diagnostics;
using System.IO;
using RotoPad.Core.Engine;

namespace RotoPad.Tests;

/// <summary>
/// FileOps 离线测试：文件/目录的复制与移动（含递归目录树、overwrite 语义）。
/// </summary>
public static class FileOpsTests
{
    public static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "rotopad_fileops_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
   // 准备一棵源目录树：src/a.txt, src/c.txt, src/sub/b.txt
            string src = Path.Combine(root, "src");
            Directory.CreateDirectory(src);
            Directory.CreateDirectory(Path.Combine(src, "sub"));
            File.WriteAllText(Path.Combine(src, "a.txt"), "A");
            File.WriteAllText(Path.Combine(src, "c.txt"), "C");
            File.WriteAllText(Path.Combine(src, "sub", "b.txt"), "B");

   // 1) 复制单个文件
            string single = Path.Combine(root, "single.txt");
            FileOps.Copy(Path.Combine(src, "a.txt"), single, false);
            EngineSmokeTests.Assert(
                "FileOps-复制文件落盘",
                File.Exists(single) && File.ReadAllText(single) == "A");

   // 2) 递归复制目录树
            string dst = Path.Combine(root, "dst");
            FileOps.Copy(src, dst, false);
            EngineSmokeTests.Assert(
                "FileOps-递归复制目录树",
                File.Exists(Path.Combine(dst, "a.txt")) &&
                File.Exists(Path.Combine(dst, "c.txt")) &&
                File.Exists(Path.Combine(dst, "sub", "b.txt")) &&
                File.ReadAllText(Path.Combine(dst, "sub", "b.txt")) == "B");

   // 3) 复制目录 overwrite=true 覆盖已修改文件
            File.WriteAllText(Path.Combine(dst, "a.txt"), "MODIFIED");
            FileOps.Copy(src, dst, true);
            EngineSmokeTests.Assert(
                "FileOps-目录复制 overwrite=true 覆盖文件",
                File.ReadAllText(Path.Combine(dst, "a.txt")) == "A");

   // 4) 移动单个文件（源消失、目标含内容）
            string mvFile = Path.Combine(root, "moved.txt");
            FileOps.Move(Path.Combine(src, "c.txt"), mvFile, false);
            EngineSmokeTests.Assert(
                "FileOps-移动文件",
                File.Exists(mvFile) && File.ReadAllText(mvFile) == "C" &&
                !File.Exists(Path.Combine(src, "c.txt")));

   // 5) 移动目录（同卷：源消失、目标含子树）
            string mvDir = Path.Combine(root, "movedDir");
            FileOps.Move(src, mvDir, false);
            EngineSmokeTests.Assert(
                "FileOps-移动目录（源消失、目标含子树）",
                !Directory.Exists(src) &&
                File.Exists(Path.Combine(mvDir, "a.txt")) &&
                File.Exists(Path.Combine(mvDir, "sub", "b.txt")));

   // 6) 移动目录 overwrite=false 且目标已存在 → 抛 IOException
            string conflict = Path.Combine(root, "conflict");
            Directory.CreateDirectory(conflict);
            File.WriteAllText(Path.Combine(conflict, "keep.txt"), "KEEP");
            bool threw = false;
            try
            {
                FileOps.Move(Path.Combine(root, "dst"), conflict, false);
            }
            catch (IOException)
            {
                threw = true;
            }

            EngineSmokeTests.Assert(
                "FileOps-移动目录 overwrite=false 目标已存在时抛异常",
                threw);

   // 7) 移动目录 overwrite=true 覆盖目标
            FileOps.Move(Path.Combine(root, "dst"), conflict, true);
            EngineSmokeTests.Assert(
                "FileOps-移动目录 overwrite=true 覆盖目标",
                File.Exists(Path.Combine(conflict, "a.txt")) &&
                File.ReadAllText(Path.Combine(conflict, "a.txt")) == "A");

   // 8) 路径防护：移动目录到自身（overwrite=true）必须被拒绝，且源目录整树保留
   //    （修复前会先 Directory.Delete 掉源目录、再 Directory.Move 失败，整树丢失）
            string guard = Path.Combine(root, "guard");
            string guardSub = Path.Combine(guard, "sub");
            Directory.CreateDirectory(guardSub);
            File.WriteAllText(Path.Combine(guard, "g.txt"), "G");
            File.WriteAllText(Path.Combine(guardSub, "g2.txt"), "G2");

            bool threwSelf = false;
            try
            {
                FileOps.Move(guard, guard, true);
            }
            catch (IOException)
            {
                threwSelf = true;
            }

            EngineSmokeTests.Assert(
                "FileOps-移动目录到自身被拒绝且源目录保留",
                threwSelf &&
                Directory.Exists(guard) &&
                File.Exists(Path.Combine(guard, "g.txt")) &&
                File.ReadAllText(Path.Combine(guard, "g.txt")) == "G" &&
                File.Exists(Path.Combine(guardSub, "g2.txt")) &&
                File.ReadAllText(Path.Combine(guardSub, "g2.txt")) == "G2");

   // 9) 同上，仅目标多一个尾部分隔符
            bool threwSlash = false;
            try
            {
                FileOps.Move(guard, guard + Path.DirectorySeparatorChar, true);
            }
            catch (IOException)
            {
                threwSlash = true;
            }

            EngineSmokeTests.Assert(
                "FileOps-移动目录到自身（仅尾部分隔符不同）被拒绝",
                threwSlash && File.Exists(Path.Combine(guardSub, "g2.txt")));

   // 10) Windows 文件系统不区分大小写：大小写不同的同一目录同样拒绝
   //     （其它平台区分大小写，这属于合法改名，跳过）
            if (OperatingSystem.IsWindows())
            {
                bool threwCase = false;
                try
                {
                    FileOps.Move(guard, Path.Combine(root, "GUARD"), true);
                }
                catch (IOException)
                {
                    threwCase = true;
                }

                EngineSmokeTests.Assert(
                    "FileOps-移动目录到自身（大小写不同）被拒绝且源目录保留",
                    threwCase && File.Exists(Path.Combine(guardSub, "g2.txt")));
            }

   // 11) 目标是源目录内部的子目录：拒绝，源目录内容不变
            bool threwInside = false;
            try
            {
                FileOps.Move(guard, guardSub, true);
            }
            catch (IOException)
            {
                threwInside = true;
            }

            EngineSmokeTests.Assert(
                "FileOps-移动目录到自身内部的子目录被拒绝且内容不变",
                threwInside &&
                File.Exists(Path.Combine(guard, "g.txt")) &&
                File.Exists(Path.Combine(guardSub, "g2.txt")));

   // 12) 复制到自身内部的子目录：拒绝，且不得产生任何嵌套副本（修复前会递归复制到路径过长）
            bool threwCopy = false;
            try
            {
                FileOps.Copy(guard, guardSub, true);
            }
            catch (IOException)
            {
                threwCopy = true;
            }

            EngineSmokeTests.Assert(
                "FileOps-复制目录到自身内部被拒绝",
                threwCopy &&
                Directory.Exists(guardSub) &&
                Directory.GetDirectories(guardSub).Length == 0 &&
                Directory.GetFiles(guardSub).Length == 1);

   // 12b) 目标是源目录的上级目录：拒绝——修复前 Move(overwrite=true) 会先把整个上级目录（连同源目录）删掉
            string parent = Path.Combine(root, "parent_dir");
            string kid = Path.Combine(parent, "kid");
            Directory.CreateDirectory(kid);
            File.WriteAllText(Path.Combine(kid, "k.txt"), "K");
            File.WriteAllText(Path.Combine(parent, "p.txt"), "P");
            bool threwParent = false;
            try
            {
                FileOps.Move(kid, parent, true);
            }
            catch (IOException)
            {
                threwParent = true;
            }

            EngineSmokeTests.Assert(
                "FileOps-移动目录到其上级目录被拒绝且上级目录与源目录都保留",
                threwParent &&
                File.Exists(Path.Combine(parent, "p.txt")) &&
                File.Exists(Path.Combine(kid, "k.txt")));

   // 13) 文件分支同样做相同路径检查：复制/移动文件到自身（overwrite=true）被拒绝，内容保留
            string gf = Path.Combine(guard, "g.txt");
            bool threwFileCopy = false;
            try
            {
                FileOps.Copy(gf, gf, true);
            }
            catch (IOException)
            {
                threwFileCopy = true;
            }

            bool threwFileMove = false;
            try
            {
                FileOps.Move(gf, gf, true);
            }
            catch (IOException)
            {
                threwFileMove = true;
            }

            EngineSmokeTests.Assert(
                "FileOps-文件复制/移动到自身被拒绝且内容保留",
                threwFileCopy && threwFileMove && File.ReadAllText(gf) == "G");

   // 14) 正常覆盖不受防护影响：复制、移动文件去覆盖另一个已存在的文件
            string over = Path.Combine(root, "over.txt");
            File.WriteAllText(over, "OLD");
            FileOps.Copy(gf, over, true);
            bool copyOver = File.ReadAllText(over) == "G";
            File.WriteAllText(over, "OLD2");
            FileOps.Move(Path.Combine(guardSub, "g2.txt"), over, true);
            EngineSmokeTests.Assert(
                "FileOps-文件复制/移动覆盖另一文件仍正常",
                copyOver &&
                File.ReadAllText(over) == "G2" &&
                !File.Exists(Path.Combine(guardSub, "g2.txt")));

   // 15) junction 别名指向源目录内部：字面路径不在源前缀下，解析真实路径后必须仍被拒绝。
            if (OperatingSystem.IsWindows())
            {
                string jRoot = Path.Combine(root, "junction_case");
                string jSrc = Path.Combine(jRoot, "src");
                string jSub = Path.Combine(jSrc, "sub");
                Directory.CreateDirectory(jSub);
                File.WriteAllText(Path.Combine(jSrc, "root.txt"), "R");
                File.WriteAllText(Path.Combine(jSub, "inside.txt"), "I");
                string alias = Path.Combine(jRoot, "alias");

                bool created = false;
                try
                {
                    var psi = new ProcessStartInfo("cmd.exe")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    psi.ArgumentList.Add("/c");
                    psi.ArgumentList.Add("mklink");
                    psi.ArgumentList.Add("/J");
                    psi.ArgumentList.Add(alias);
                    psi.ArgumentList.Add(jSub);
                    using var proc = Process.Start(psi);
                    proc?.WaitForExit(5000);
                    created = proc?.ExitCode == 0 && Directory.Exists(alias);
                }
                catch
                {
                    created = false;
                }

                if (created)
                {
                    bool copyBlocked = false;
                    try { FileOps.Copy(jSrc, alias, true); }
                    catch (IOException) { copyBlocked = true; }
                    bool moveBlocked = false;
                    try { FileOps.Move(jSrc, alias, true); }
                    catch (IOException) { moveBlocked = true; }

                    EngineSmokeTests.Assert("FileOps-junction 指向源内部时复制被拒绝且不产生嵌套副本",
                        copyBlocked && !Directory.Exists(Path.Combine(jSub, "sub")));
                    EngineSmokeTests.Assert("FileOps-junction 指向源内部时移动被拒绝且源保留",
                        moveBlocked && File.Exists(Path.Combine(jSrc, "root.txt"))
                        && File.Exists(Path.Combine(jSub, "inside.txt")));
                    try { Directory.Delete(alias, false); } catch { /* junction 清理失败在下方兜底 */ }
                }
                else
                {
                    EngineSmokeTests.Assert("FileOps-创建 Windows junction 测试环境", false, "mklink /J 失败");
                }
            }
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch
            {
   // 忽略清理失败
            }
        }
    }
}
