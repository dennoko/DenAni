using System;
using Dennokoworks.DenAni.IK.Xpbd;
using UnityEngine;

namespace Dennokoworks.DenAni.IK.Contacts
{
    /// <summary>接触の問い合わせの対象を表す粒子の印。</summary>
    [Flags]
    public enum ContactParticleFlags : byte
    {
        None = 0,
        /// <summary>床や障害物（シーンの Collider）と接触する粒子（足、つま先、膝、手、肘、Hips、頭）。</summary>
        Environment = 1,
        /// <summary>体のカプセルと接触する粒子（手、前腕）。</summary>
        BodyQuery = 2,
    }

    /// <summary>
    /// 接触の提供者（ARCHITECTURE.md §10.7）。粒子の位置と半径から、接触の拘束（法線、点、半径）を作る。
    /// IK 側には契約と純ロジックの実装（<see cref="FloorPlane"/>、<see cref="BodyCapsules"/>）だけを置き、
    /// シーンの Collider への問い合わせは Editor.Features.Colliders の実装が行う。
    /// 反復中に呼ばれるので、アロケーションをしないこと。
    /// </summary>
    public interface IContactProvider
    {
        /// <summary>
        /// 接触を output に書き、書いた数を返す（output.Length を超えないこと）。
        /// 書いた拘束は、不等式 Normal · (x − Point) − Radius ≥ 0 として解かれる。まだ接していなくても、近い粒子の拘束は出してよい。
        /// </summary>
        int Collect(ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> radii, ReadOnlySpan<ContactParticleFlags> flags, Span<ContactConstraint> output);
    }
}
