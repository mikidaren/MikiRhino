namespace MikiRhino.Tools.Drawing.Localization;

public static class DrawingI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>
    {
        ["drawing.multiplePochePlanes"] = ("Use one clipping plane for a filled section. Its hatch must have the same cut boundary as its linework.", "剖面填充仅支持一个有效剖切平面，请确保填充边界与剖面线稿一致。"),
        ["drawing.invalidLoops"] = ("Supply separated, simple, closed section boundaries at the model tolerance.", "请提供在模型公差范围内闭合、互不接触且无自交的剖面边界。"),
        ["drawing.dimensionFit"] = ("Dimensions or levels overlap or exceed the view. Check the ordered metre coordinates and annotation scale.", "尺寸或标高重叠或超出视图。请检查以米为单位的有序坐标和标注比例。"),
        ["drawing.tool.dimensions"] = ("Dimension a generated view along one edge. Ordered coordinatesM are measured from the view's lower-left corner. Levels are metres relative to the elevation at that corner (datumHeightM). Supply the approved drawing scale.", "沿指定方向标注已生成的图纸。coordinatesM 为相对视图左下角的有序米制坐标。标高单位为米，左下角处标高由 datumHeightM 指定。请提供已批准的制图比例。"),
        ["drawing.cell.Project"] = ("Project", "项目"),
        ["drawing.cell.DrawingTitle"] = ("Drawing title", "图名"),
        ["drawing.cell.SheetNumber"] = ("Sheet number", "图号"),
        ["drawing.cell.Scale"] = ("Scale", "比例"),
        ["drawing.cell.Date"] = ("Date", "日期"),
        ["drawing.cell.Revision"] = ("Revision", "版本"),
        ["drawing.invalidPaper"] = ("Choose a supported paper format and orientation.", "请选择支持的纸张规格和方向。"),
        ["drawing.invalidScale"] = ("Use a standard scale of 1:20, 1:50, 1:100, 1:200 or 1:500.", "请使用 1:20、1:50、1:100、1:200 或 1:500 标准比例。"),
        ["drawing.invalidUnits"] = ("The document must use a supported physical length unit.", "文档必须使用支持的物理长度单位。"),
        ["drawing.invalidExtent"] = ("Provide one to four uniquely named views with finite positive extents and valid sheet margins.", "请提供一到四个名称唯一、范围为有限正值的视图，并设置有效图纸边距。"),
        ["drawing.invalidName"] = ("Use a nonempty drawing name without layer separators or reserved characters.", "请使用非空图纸名称，且不含图层分隔符或保留字符。"),
        ["drawing.invalidStyle"] = ("The drawing line role is unsupported.", "不支持该图纸线条类别。"),
        ["drawing.doesNotFit"] = ("The views do not fit at the requested scale. Choose a larger sheet or a smaller supported scale.", "视图在请求比例下无法放入图纸。请选择更大纸张或更小的支持比例。"),
        ["drawing.invalidPath"] = ("Choose an absolute local .pdf file path in an existing directory, without links, traversal or device names.", "请选择现有目录中的本地绝对 .pdf 文件路径，不可包含链接、路径穿越或设备名称。"),
        ["drawing.overwriteDenied"] = ("The PDF already exists. Explicitly approve overwrite=true for this exact destination before exporting.", "PDF 已存在。导出前请明确批准对此目标路径执行 overwrite=true。"),
        ["drawing.targetChanged"] = ("The PDF destination changed during export. No racing file was overwritten; review the destination and any recovery path before retrying.", "PDF 目标在导出期间发生更改。未覆盖并发文件；重试前请检查目标和恢复路径。"),
        ["drawing.pdfEmpty"] = ("Rhino did not produce a nonempty PDF with a valid PDF header.", "Rhino 未生成具有有效 PDF 文件头的非空 PDF。"),
        ["drawing.pdfFailed"] = ("PDF export failed. File operations are outside CAD Undo; inspect the destination and any reported recovery path.", "PDF 导出失败。文件操作不属于 CAD 撤销范围；请检查目标和报告的恢复路径。"),
        ["drawing.nativeFailed"] = ("Rhino could not complete or verify the drawing operation.", "Rhino 无法完成或核验图纸操作。"),
        ["drawing.viewMissing"] = ("The named view or clipping plane is missing or cannot produce a parallel drawing.", "命名视图或剖切平面不存在，或无法生成平行投影图。"),
        ["drawing.nameExists"] = ("That drawing view or layout name already exists. Choose a new name to preserve existing output.", "该图纸视图或布局名称已存在。请选择新名称以保留现有输出。"),
        ["drawing.geometryMissing"] = ("The requested drawing geometry is missing, invalid, unsupported or not visible.", "请求的图纸几何不存在、无效、不受支持或不可见。"),
        ["drawing.noCurves"] = ("Hidden-line computation produced no drawable curves.", "隐藏线计算未生成可绘制曲线。"),
        ["drawing.transaction"] = ("MikiRhino drawing batch", "MikiRhino 图纸批次"),
        ["drawing.tool.section"] = ("Create a named clipping plane. For poche, set includePoche and pochePattern. Supply objectIds to restrict the cut; otherwise visible solids are included. Line spacing is 3.175 model mm unless an approved scaleDenominator sets the same spacing on paper. Positions and extents are metres; positive direction is +Z for xy, +Y for xz and +X for yz. The opposite direction reverses the normal.", "创建命名剖切平面。剖面填充可启用 includePoche 并指定 pochePattern。objectIds 限定剖切范围，默认使用可见实体。线间距默认为模型 3.175 毫米，指定已批准的 scaleDenominator 后表示纸面 3.175 毫米。位置与范围单位为米；正向分别为 xy 的 +Z、xz 的 +Y 和 yz 的 +X，反向翻转法线。"),
        ["drawing.tool.make2d"] = ("Compute flattened native hidden-line curves from one named parallel view or clipping plane, retaining Cut, Visible, Hidden and Silhouette roles on styled drawing layers.", "根据一个命名平行视图或剖切平面计算原生二维隐藏线曲线，在设置样式的图纸图层上保留剖切、可见、隐藏及轮廓类别。"),
        ["drawing.tool.layout"] = ("Compose one to four generated drawing views on a paper layout with isolated, scaled, locked details and a titleblock. Review and approve the exact physical scale basis before invoking.", "将一到四个已生成图纸视图组合到纸张布局，创建隔离、按比例并锁定的详图及标题栏。调用前请审核并批准准确的物理比例依据。"),
        ["drawing.tool.pdf"] = ("Export only the specified layouts as vector PDF, verify the bytes, and publish the file. Explicit destructive-change approval is always required; overwrite=true authorizes replacing only the unchanged destination. File writes are outside CAD Undo.", "仅将指定布局导出为矢量 PDF，核验字节并发布文件。始终需要明确批准破坏性更改；overwrite=true 仅授权替换未更改的目标文件。文件写入不属于 CAD 撤销范围。")
    };

    public static string Text(string key, string locale = "en") => Messages.TryGetValue(key, out var text)
        ? locale == "zh-CN" ? text.Zh : text.En : key;

    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale));
        error.Data["i18nKey"] = key;
        return error;
    }
}
