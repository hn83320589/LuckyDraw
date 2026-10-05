namespace LuckyDraw.Core.Services;

/// <summary>
/// Excel 檔案的中文欄名與工作表名稱。
/// 刻意全用中文,讓非技術人員直接打開檔案就看得懂。
/// 欄名集中在這裡,讀取與寫入共用同一份定義,不會兩邊各寫一份字串而寫歪。
/// </summary>
public static class ExcelSchema
{
    /// <summary>布林值在 Excel 中的呈現。</summary>
    public const string Yes = "是";

    public const string No = "否";

    /// <summary>人員名單(必要檔案,對應現場既有的「摸彩名單.xlsx」)。</summary>
    public static class Participants
    {
        public const string Department = "單位";
        public const string Name = "姓名";
        public const string MainStatus = "抽獎狀態";
        public const string BonusStatus = "加碼狀態";
    }

    /// <summary>獎項清單(允許不存在,系統自動產生空白檔)。</summary>
    public static class Prizes
    {
        public const string SheetName = "獎項清單";

        public const string Order = "順序";
        public const string Name = "名稱";
        public const string Quantity = "數量";
        public const string IsBonusRound = "是否加碼場次";
        public const string IsCompleted = "是否完成";
        public const string ExcludeMainWinners = "排除已中獎者";

        public static readonly string[] Headers =
            [Order, Name, Quantity, IsBonusRound, IsCompleted, ExcludeMainWinners];
    }

    /// <summary>中獎名單(單一獎項)與中獎總表。</summary>
    public static class Winners
    {
        public const string MasterSheetName = "中獎總表";
        public const string FallbackSheetName = "中獎名單";

        public const string PrizeName = "獎項";
        public const string Department = "單位";
        public const string Name = "姓名";

        /// <summary>
        /// 留白的簽收欄。現場沒有即時列印 PDF 時,直接把這份 Excel 印出來就是簽收名冊。
        /// </summary>
        public const string Signature = "簽收";

        public static readonly string[] Headers = [PrizeName, Department, Name, Signature];
    }
}
