using System.Collections.Generic;
using UnityEngine;

// Adds a context header to the native virtualized book; does not own its list geometry.
public sealed class LocalEquipmentOverviewHeader : MonoBehaviour
{
    private BscBookDialog book;
    private LocalShopWidgets widgets;
    private UILabel title;
    private UILabel summary;
    private UIEventListener toggle;
    private readonly Dictionary<GameObject, bool> tabs = new Dictionary<GameObject, bool>();
    private bool hidingTabs;

    public static void Attach(BscBookDialog owner)
    {
        var header = owner.GetComponent<LocalEquipmentOverviewHeader>();
        if (header == null) { header = owner.gameObject.AddComponent<LocalEquipmentOverviewHeader>(); header.book = owner; }
    }
    public void Refresh()
    {
        bool show = book != null && book.IsEquipmentOverview;
        if (show && widgets == null)
        {
            widgets = new LocalShopWidgets(transform, "EquipmentOverviewHeader", -90);
            title = widgets.Label(0, 0, string.Empty, 28, LocalShopWidgets.Ink, UIWidget.Pivot.Left);
            summary = widgets.Label(0, 0, string.Empty, 21, LocalShopWidgets.Ink, UIWidget.Pivot.Left);
            toggle = widgets.Button(0, 0, 210, "显示全部等级", book.ToggleOverviewVersions);
        }
        if (show && !hidingTabs)
        {
            Transform root = transform.Find("MyCard_CardList_Small/02_MenuTopRoot/TopMenuBookContents/03_SortingBtn");
            if (root != null) foreach (Transform child in root) { tabs[child.gameObject] = child.gameObject.activeSelf; child.gameObject.SetActive(false); }
            hidingTabs = true;
        }
        if (!show) RestoreTabs();
        if (widgets != null) widgets.Root.gameObject.SetActive(show);
        if (!show) return;
        title.text = book.OverviewTitle;
        summary.text = book.coLabelCollectCount.text;
        widgets.Caption(toggle).text = book.AllOverviewVersions ? "收起强化版本" : "显示全部等级";
        Rect view = LocalUiPageCanvas.Viewport(transform);
        title.lineWidth = Mathf.Max(180, Mathf.RoundToInt(view.width - 430));
        title.maxLineCount = 1;
        summary.lineWidth = Mathf.Max(180, Mathf.RoundToInt(view.width - 180));
        summary.maxLineCount = 1;
        LocalPageGeometry.At(transform, title.transform, view.xMin + 130, view.yMax - 65);
        LocalPageGeometry.At(transform, summary.transform, view.xMin + 85, view.yMax - 125);
        LocalPageGeometry.At(transform, toggle.transform, view.xMax - 140, view.yMax - 65);
        LocalPageGeometry.At(transform, widgets.Caption(toggle).transform, view.xMax - 140, view.yMax - 65);
    }
    private void RestoreTabs()
    {
        if (!hidingTabs) return;
        foreach (var tab in tabs) if (tab.Key != null) tab.Key.SetActive(tab.Value);
        tabs.Clear(); hidingTabs = false;
    }
    private void LateUpdate() { Refresh(); }
    private void OnDisable() { RestoreTabs(); }
}
