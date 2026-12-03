using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace LocationGeneration;

public class Dialog_SaveMaps : Window
{
    private enum Page
    {
        Save,
        Load
    }

    private Page currentPage;
    private string blueprintName = "";
    private bool saveHomeArea;
    private BlueprintContents saveContents = BlueprintContents.All;
    private BlueprintContents loadContents = BlueprintContents.All;
    private bool overwriteMap;
    private bool preserveCurrentColonists;
    private bool excludeImportedPawns;
    private List<FileInfo> blueprintFiles = [];
    private FileInfo selectedFile;
    private Vector2 fileScrollPosition;
    private Texture2D selectedThumbnail;
    private string loadedThumbnailPath;

    public Dialog_SaveMaps()
    {
        forcePause = true;
        doCloseX = true;
        doCloseButton = false;
        absorbInputAroundWindow = true;
        closeOnAccept = false;
        closeOnClickedOutside = false;
        RefreshFiles();
    }

    public override Vector2 InitialSize => new(900f, 620f);

    public override void DoWindowContents(Rect inRect)
    {
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, inRect.width, 34f), "SaveMaps");
        Text.Font = GameFont.Small;

        var tabWidth = (inRect.width - 8f) / 2f;
        if (Widgets.ButtonText(new Rect(0f, 38f, tabWidth, 32f), "SaMa.ui.save".Translate()))
        {
            currentPage = Page.Save;
        }

        if (Widgets.ButtonText(new Rect(tabWidth + 8f, 38f, tabWidth, 32f), "SaMa.ui.load".Translate()))
        {
            currentPage = Page.Load;
            RefreshFiles();
        }

        var contentRect = new Rect(0f, 78f, inRect.width, inRect.height - 88f);
        if (currentPage == Page.Save)
        {
            DrawSavePage(contentRect);
        }
        else
        {
            DrawLoadPage(contentRect);
        }
    }

    private void DrawSavePage(Rect rect)
    {
        var y = rect.y + 8f;
        Widgets.Label(new Rect(rect.x + 8f, y, 130f, 28f), "SaMa.ui.name".Translate());
        blueprintName = Widgets.TextField(new Rect(rect.x + 145f, y, rect.width - 155f, 28f), blueprintName);
        y += 42f;

        Widgets.Label(new Rect(rect.x + 8f, y, 130f, 28f), "SaMa.ui.scope".Translate());
        var fullMapRect = new Rect(rect.x + 145f, y, 180f, 30f);
        var homeAreaRect = new Rect(rect.x + 335f, y, 180f, 30f);
        if (Widgets.ButtonText(fullMapRect, "SaMa.ui.fullMap".Translate() + (saveHomeArea ? "" : "  ✓")))
        {
            saveHomeArea = false;
        }

        if (Widgets.ButtonText(homeAreaRect, "SaMa.ui.homeArea".Translate() + (saveHomeArea ? "  ✓" : "")))
        {
            saveHomeArea = true;
        }

        y += 44f;
        Widgets.Label(new Rect(rect.x + 8f, y, rect.width - 16f, 26f), "SaMa.ui.contents".Translate());
        y += 30f;
        DrawContentCheckboxes(new Rect(rect.x + 8f, y, rect.width - 16f, 220f), false);

        var buttonRect = new Rect(rect.xMax - 170f, rect.yMax - 42f, 160f, 34f);
        if (Widgets.ButtonText(buttonRect, "SaMa.ui.save".Translate()))
        {
            SaveBlueprint();
        }
    }

    private void DrawLoadPage(Rect rect)
    {
        var listWidth = rect.width * 0.42f;
        var listHeader = new Rect(rect.x + 8f, rect.y + 4f, listWidth - 8f, 28f);
        Widgets.Label(listHeader, "SaMa.ui.selectBlueprint".Translate());

        var listOutRect = new Rect(rect.x + 8f, rect.y + 34f, listWidth - 16f, rect.height - 90f);
        var viewHeight = Math.Max(listOutRect.height, blueprintFiles.Count * 36f);
        var viewRect = new Rect(0f, 0f, listOutRect.width - 16f, viewHeight);
        Widgets.BeginScrollView(listOutRect, ref fileScrollPosition, viewRect, true);
        var y = 0f;
        foreach (var file in blueprintFiles)
        {
            var rowRect = new Rect(0f, y, viewRect.width, 34f);
            if (selectedFile != null && file.FullName == selectedFile.FullName)
            {
                Widgets.DrawHighlight(rowRect);
            }

            if (Widgets.ButtonText(rowRect, Path.GetFileNameWithoutExtension(file.Name)))
            {
                selectedFile = file;
                LoadSelectedThumbnail();
            }

            y += 36f;
        }

        Widgets.EndScrollView();

        var rightX = rect.x + listWidth;
        var rightWidth = rect.width - listWidth - 8f;
        var nameRect = new Rect(rightX, rect.y + 4f, rightWidth, 24f);
        if (selectedFile == null)
        {
            Widgets.Label(nameRect, "SaMa.ui.noBlueprints".Translate());
        }
        else
        {
            Widgets.Label(nameRect, Path.GetFileNameWithoutExtension(selectedFile.Name));
            Widgets.Label(new Rect(rightX, rect.y + 28f, rightWidth, 20f),
                selectedFile.LastWriteTime.ToString("yyyy-MM-dd HH:mm") + "  •  " +
                (selectedFile.Length / 1024f).ToString("N0") + " KB");
        }

        var previewRect = new Rect(rightX, rect.y + 52f, rightWidth, 148f);
        Widgets.DrawBox(previewRect);
        if (selectedThumbnail != null)
        {
            GUI.DrawTexture(previewRect.ContractedBy(4f), selectedThumbnail, ScaleMode.ScaleToFit, true);
        }
        else
        {
            Widgets.Label(previewRect, "SaMa.ui.noPreview".Translate());
        }

        Widgets.Label(new Rect(rightX, rect.y + 204f, rightWidth, 24f), "SaMa.ui.contents".Translate());
        DrawContentCheckboxes(new Rect(rightX, rect.y + 228f, rightWidth, 136f), true);

        var optionY = rect.y + 372f;
        Widgets.CheckboxLabeled(new Rect(rightX, optionY, rightWidth, 28f),
            "SaMa.ui.overwriteMap".Translate(), ref overwriteMap);
        optionY += 30f;
        if (overwriteMap)
        {
            Widgets.CheckboxLabeled(new Rect(rightX, optionY, rightWidth, 28f),
                "SaMa.ui.preserveColonists".Translate(), ref preserveCurrentColonists);
            optionY += 30f;
        }

        Widgets.CheckboxLabeled(new Rect(rightX, optionY, rightWidth, 28f),
            "SaMa.ui.excludeImportedPawns".Translate(), ref excludeImportedPawns);

        var renderRect = new Rect(rect.x + 8f, rect.yMax - 42f, 150f, 34f);
        var deleteRect = new Rect(rightX, rect.yMax - 42f, 120f, 34f);
        var loadRect = new Rect(rect.xMax - 170f, rect.yMax - 42f, 160f, 34f);

        if (Widgets.ButtonText(renderRect, "SaMa.ui.forceRender".Translate()))
        {
            ForceRegenerateCurrentMap();
        }
        if (selectedFile != null && Widgets.ButtonText(deleteRect, "Delete".Translate()))
        {
            var fileToDelete = selectedFile;
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                "ConfirmDelete".Translate(fileToDelete.Name), delegate
                {
                    try
                    {
                        var thumbnailPath = BlueprintUtility.GetThumbnailPath(fileToDelete.FullName);
                        fileToDelete.Delete();
                        if (File.Exists(thumbnailPath))
                        {
                            File.Delete(thumbnailPath);
                        }

                        RefreshFiles();
                    }
                    catch (Exception ex)
                    {
                        Log.Error("[SaveMaps] Failed to delete blueprint: " + ex);
                        Messages.Message("SaMa.ui.deleteFailed".Translate(), MessageTypeDefOf.RejectInput, false);
                    }
                }, true, null, WindowLayer.Dialog));
        }

        if (Widgets.ButtonText(loadRect, "SaMa.ui.load".Translate()))
        {
            LoadSelectedBlueprint();
        }
    }


    private static void ForceRegenerateCurrentMap()
    {
        var map = Find.CurrentMap;
        if (map == null)
        {
            Messages.Message("SaMa.ui.noMap".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }

        var component = map.GetComponent<MapComponentGeneration>();
        if (component == null || !component.ForceRegenerateMap())
        {
            Messages.Message("SaMa.ui.forceRenderFailed".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }

        Messages.Message("SaMa.ui.forceRenderDone".Translate(), MessageTypeDefOf.TaskCompletion, false);
    }

    private void DrawContentCheckboxes(Rect rect, bool loading)
    {
        var selected = loading ? loadContents : saveContents;
        var columnWidth = (rect.width - 16f) / 2f;
        DrawContentCheckbox(new Rect(rect.x, rect.y, columnWidth, 28f), "SaMa.ui.pawns".Translate(),
            BlueprintContents.Pawns, ref selected);
        DrawContentCheckbox(new Rect(rect.x, rect.y + 34f, columnWidth, 28f), "SaMa.ui.buildings".Translate(),
            BlueprintContents.Buildings, ref selected);
        DrawContentCheckbox(new Rect(rect.x, rect.y + 68f, columnWidth, 28f), "SaMa.ui.items".Translate(),
            BlueprintContents.Items, ref selected);
        DrawContentCheckbox(new Rect(rect.x, rect.y + 102f, columnWidth, 28f), "SaMa.ui.filth".Translate(),
            BlueprintContents.Filth, ref selected);
        DrawContentCheckbox(new Rect(rect.x + columnWidth + 16f, rect.y, columnWidth, 28f),
            "SaMa.ui.plants".Translate(), BlueprintContents.Plants, ref selected);
        DrawContentCheckbox(new Rect(rect.x + columnWidth + 16f, rect.y + 34f, columnWidth, 28f),
            "SaMa.ui.terrain".Translate(), BlueprintContents.Terrain, ref selected);
        DrawContentCheckbox(new Rect(rect.x + columnWidth + 16f, rect.y + 68f, columnWidth, 28f),
            "SaMa.ui.roofs".Translate(), BlueprintContents.Roofs, ref selected);

        if (loading)
        {
            loadContents = selected;
        }
        else
        {
            saveContents = selected;
        }
    }

    private static void DrawContentCheckbox(Rect rect, string label, BlueprintContents flag,
        ref BlueprintContents selected)
    {
        var enabled = (selected & flag) != 0;
        Widgets.CheckboxLabeled(rect, label, ref enabled);
        selected = enabled ? selected | flag : selected & ~flag;
    }

    private void SaveBlueprint()
    {
        var map = Find.CurrentMap;
        if (map == null)
        {
            Messages.Message("SaMa.ui.noMap".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }

        var safeName = GenText.SanitizeFilename(blueprintName.Trim());
        if (safeName.NullOrEmpty())
        {
            Messages.Message("NameIsInvalid".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }

        var path = BlueprintUtility.GetConfigPath(safeName);
        Action saveAction = delegate
        {
            try
            {
                if (saveHomeArea)
                {
                    BlueprintUtility.SaveHomeArea(path, map, true, saveContents);
                }
                else
                {
                    BlueprintUtility.SaveEverything(path, map, true, saveContents);
                }

                try
                {
                    BlueprintUtility.SaveThumbnail(path, map, saveHomeArea, saveContents);
                }
                catch (Exception thumbnailException)
                {
                    Log.Warning("[SaveMaps] Could not create blueprint preview: " + thumbnailException);
                }

                Messages.Message("SaMa.ui.saved".Translate(safeName), MessageTypeDefOf.TaskCompletion, false);
                RefreshFiles();
                selectedFile = blueprintFiles.FirstOrDefault(file => file.FullName == path);
                loadedThumbnailPath = null;
                LoadSelectedThumbnail();
            }
            catch (Exception ex)
            {
                Log.Error("[SaveMaps] Failed to save blueprint: " + ex);
                Messages.Message("SaMa.ui.saveFailed".Translate(), MessageTypeDefOf.RejectInput, false);
            }
        };

        if (File.Exists(path))
        {
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                "SaMa.ui.overwriteConfirm".Translate(safeName), saveAction, true, null, WindowLayer.Dialog));
        }
        else
        {
            saveAction();
        }
    }

    private void LoadSelectedBlueprint()
    {
        if (selectedFile == null || !selectedFile.Exists)
        {
            Messages.Message("SaMa.ui.noBlueprintSelected".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }

        var map = Find.CurrentMap;
        if (map == null)
        {
            Messages.Message("SaMa.ui.noMap".Translate(), MessageTypeDefOf.RejectInput, false);
            return;
        }

        Action loadAction = delegate
        {
            var filePath = selectedFile.FullName;
            Find.WindowStack.TryRemove(this);
            try
            {
                var loaded = SettlementGeneration.TryDoSettlementGeneration(map, filePath, null, Faction.OfPlayer,
                    false, overwriteMap, overwriteMap && preserveCurrentColonists, excludeImportedPawns, loadContents);
                if (loaded)
                {
                    Messages.Message("SaMa.ui.loaded".Translate(Path.GetFileNameWithoutExtension(filePath)),
                        MessageTypeDefOf.TaskCompletion, false);
                }
                else
                {
                    Messages.Message("SaMa.ui.loadFailed".Translate(), MessageTypeDefOf.RejectInput, false);
                }
            }
            catch (Exception ex)
            {
                Log.Error("[SaveMaps] Failed to load blueprint: " + ex);
                Messages.Message("SaMa.ui.loadFailed".Translate(), MessageTypeDefOf.RejectInput, false);
            }
        };

        if (overwriteMap)
        {
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                "SaMa.ui.loadOverwriteConfirm".Translate(), loadAction, true, null, WindowLayer.Dialog));
        }
        else
        {
            loadAction();
        }
    }

    private void RefreshFiles()
    {
        try
        {
            Directory.CreateDirectory(BlueprintUtility.GetConfigPath());
            var selectedPath = selectedFile?.FullName;
            blueprintFiles = new DirectoryInfo(BlueprintUtility.GetConfigPath())
                .GetFiles("*.xml")
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .ToList();
            selectedFile = selectedPath == null
                ? blueprintFiles.FirstOrDefault()
                : blueprintFiles.FirstOrDefault(file => file.FullName == selectedPath) ?? blueprintFiles.FirstOrDefault();
            LoadSelectedThumbnail();
        }
        catch (Exception ex)
        {
            Log.Error("[SaveMaps] Failed to enumerate blueprints: " + ex);
            blueprintFiles = [];
            selectedFile = null;
            LoadSelectedThumbnail();
        }
    }

    private void LoadSelectedThumbnail()
    {
        var path = selectedFile == null ? null : BlueprintUtility.GetThumbnailPath(selectedFile.FullName);
        if (path == loadedThumbnailPath && selectedThumbnail != null)
        {
            return;
        }

        if (selectedThumbnail != null)
        {
            UnityEngine.Object.Destroy(selectedThumbnail);
            selectedThumbnail = null;
        }

        loadedThumbnailPath = path;
        if (path == null || !File.Exists(path))
        {
            return;
        }

        try
        {
            selectedThumbnail = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!selectedThumbnail.LoadImage(File.ReadAllBytes(path)))
            {
                UnityEngine.Object.Destroy(selectedThumbnail);
                selectedThumbnail = null;
            }
        }
        catch (Exception ex)
        {
            Log.Warning("[SaveMaps] Could not load blueprint preview: " + ex);
            if (selectedThumbnail != null)
            {
                UnityEngine.Object.Destroy(selectedThumbnail);
                selectedThumbnail = null;
            }
        }
    }

    public override void PostClose()
    {
        if (selectedThumbnail != null)
        {
            UnityEngine.Object.Destroy(selectedThumbnail);
            selectedThumbnail = null;
        }

        base.PostClose();
    }
}
