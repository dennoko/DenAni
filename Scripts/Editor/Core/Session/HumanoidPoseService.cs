using System;
using Dennokoworks.DenAni.Editor.Core.Extensibility;
using Dennokoworks.DenAni.Editor.Core.Operations;
using Dennokoworks.DenAni.Humanoid.Conversion;
using Dennokoworks.DenAni.IK.Rig;
using Dennokoworks.DenAni.Model.Extensions;

namespace Dennokoworks.DenAni.Editor.Core.Session
{
    /// <summary>
    /// アバターに付随する Humanoid の姿勢のサービス（変換器と RigDescriptor）。
    /// <see cref="AvatarContext.GetService{T}"/> で取得する。Suspend で破棄され、Resume で作り直される（プロキシ骨格を持つため）。
    /// </summary>
    public sealed class HumanoidPoseService : IAvatarService
    {
        private IHumanoidPoseConverter m_Converter;

        public HumanoidPoseService(IHumanoidPoseConverter converter, RigDescriptor rig)
        {
            m_Converter = converter ?? throw new ArgumentNullException(nameof(converter));
            Rig = rig;
            Context = new HumanoidPoseContext(converter, rig);
        }

        /// <summary>変換器（破棄後は null）。</summary>
        public IHumanoidPoseConverter Converter => m_Converter;
        /// <summary>RigDescriptor（解析に失敗したら null。そのときは IK を使えない）。</summary>
        public RigDescriptor Rig { get; }
        /// <summary>オペレーションに渡す一式。</summary>
        public HumanoidPoseContext Context { get; }
        public bool IsDisposed => m_Converter == null;

        public void Dispose()
        {
            m_Converter?.Dispose();
            m_Converter = null;
        }

        /// <summary>セッションのアバターのサービス（無い、または Humanoid でなければ null）。</summary>
        public static HumanoidPoseService Get(EditSession session)
        {
            var s = session?.Avatar?.GetService<HumanoidPoseService>();
            return s != null && !s.IsDisposed ? s : null;
        }
    }

    /// <summary>
    /// <see cref="HumanoidPoseService"/> を作るファクトリ。Humanoid のアバターだけで、
    /// プロキシ骨格の変換器（<see cref="ProxyPoseConverter"/>）と RigAnalyzer の結果を作る。
    /// AnimationMode を始める前（セッションの開始・再開時）に呼ばれるので、バインドポーズはアバターの素の姿勢になる。
    /// </summary>
    [DenAniExtension("core.humanoidPose", Order = 0)]
    public sealed class HumanoidPoseServiceFactory : IAvatarServiceFactory
    {
        public Type ServiceType => typeof(HumanoidPoseService);

        public bool IsSupported(AvatarContext avatar) =>
            avatar != null && avatar.IsHumanoid && avatar.Animator != null && avatar.AvatarAsset != null && avatar.AvatarAsset.isValid && avatar.AvatarAsset.isHuman;

        public IAvatarService Create(AvatarContext avatar)
        {
            var converter = ProxyPoseConverter.Create(avatar.Animator);
            RigDescriptor rig = null;
            try
            {
                rig = RigAnalyzer.Analyze(converter, avatar.AvatarAsset, avatar.HumanScale);
            }
            catch (Exception e)
            {
                // 必須のボーンが無いなど。FK とミラーは使えるので、IK だけを無効にする
                UnityEngine.Debug.LogWarning("[DenAni] IK is unavailable for this avatar: " + e.Message);
            }
            try
            {
                return new HumanoidPoseService(converter, rig);
            }
            catch
            {
                converter.Dispose();
                throw;
            }
        }
    }
}
