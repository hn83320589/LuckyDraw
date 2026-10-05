using System.Security.Cryptography;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 隨機數來源。抽出成 interface 只為了讓抽獎邏輯可以用決定性的假亂數做單元測試,
/// 正式執行一律使用 <see cref="CryptoRandomSource"/>。
/// </summary>
public interface IRandomSource
{
    /// <summary>回傳 <c>[0, exclusiveMax)</c> 區間內均勻分布的隨機整數。</summary>
    int Next(int exclusiveMax);
}

/// <summary>
/// 以 <see cref="RandomNumberGenerator"/> 為基礎的密碼學安全亂數。
/// 刻意不使用一般 <see cref="Random"/> 或「GUID 排序」這類取巧做法,
/// 避免抽獎公正性遭到質疑。
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int Next(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}
