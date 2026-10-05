using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// Excel 讀寫。所有檔案 IO 都收斂在這一層,其他 Service 不碰檔案系統。
/// </summary>
public interface IExcelService
{
    /// <summary>
    /// 讀取人員名單。<b>這是必要檔案</b>,不存在時拋出 <see cref="FileNotFoundException"/> 阻擋系統啟動。
    /// </summary>
    IReadOnlyList<Participant> LoadParticipants(string path);

    /// <summary>
    /// 把人員的抽獎狀態與加碼狀態回寫到人員名單。
    /// </summary>
    /// <remarks>
    /// 就地更新:原檔的其他欄位(承辦人自行加的電話、分機等)與格式一律保留,
    /// 只補上/覆寫兩個狀態欄。狀態欄不存在時會自動新增。
    /// 回寫前逐列比對姓名,對不上就整份中止,絕不把狀態寫到別人身上。
    /// </remarks>
    void SaveParticipants(string path, IEnumerable<Participant> participants);

    /// <summary>
    /// 讀取獎項清單。檔案不存在時自動產生一份帶欄位標題的空白檔並回傳空清單,不視為錯誤。
    /// </summary>
    IReadOnlyList<Prize> LoadOrCreatePrizes(string path);

    /// <summary>
    /// 將獎項清單整份寫回檔案。
    /// <b>只在「獎項確認完成」與「使用者手動觸發更新」兩個時機呼叫</b>,
    /// 絕不可在 <see cref="PrizeService.AddPrize"/> 內部呼叫。
    /// </summary>
    void SavePrizeList(string path, IEnumerable<Prize> prizes);

    /// <summary>產出單一獎項的中獎名單 Excel。</summary>
    void ExportWinnerList(string path, Prize prize, IEnumerable<Participant> winners);

    /// <summary>中獎名單總表。檔案不存在時自動產生帶欄位標題的空白檔;已存在則不動。</summary>
    void EnsureWinnerMasterFileExists(string path);
}
