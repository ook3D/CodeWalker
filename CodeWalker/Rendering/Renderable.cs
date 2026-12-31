using CodeWalker.GameFiles;
using CodeWalker.Rendering.Direct3D12;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Device = CodeWalker.Rendering.Direct3D12.Device;
using Buffer = CodeWalker.Rendering.Direct3D12.Buffer;
using CodeWalker.World;
using SharpDX.Direct3D;
using SharpDX;

namespace CodeWalker.Rendering
{
    public struct RenderableInst
    {
        public Renderable Renderable;
        public Vector3 CamRel;
        public Vector3 Position;
        public Vector3 BBMin;
        public Vector3 BBMax;
        public Vector3 BSCenter;
        public float Radius;
        public float Distance;
        public Quaternion Orientation;
        public Vector3 Scale;
        public uint TintPaletteIndex;
        public bool CastShadow;
        public bool IsInterior;
        public Vector2? AmbientScale;
        internal GpuInstance? GpuInstance; //the GPU draws the geometries that it can, and the shadows of those that have OnGpu set
        public uint InstanceId; //same for all geometries of one submitted renderable, so its entity vars upload once. 0 = none
    }
    public struct RenderableGeometryInst
    {
        public RenderableGeometry Geom;
        public RenderableInst Inst;
    }
    public struct RenderableLightInst
    {
        public RenderableLight Light;
        public Vector3 EntityPosition;
        public Quaternion EntityRotation;
    }

    public struct RenderableBoundCompositeInst
    {
        public RenderableBoundComposite Renderable;
        public Vector3 CamRel;
        public Vector3 Position;
        public Quaternion Orientation;
        public Vector3 Scale;
    }
    public struct RenderableBoundGeometryInst
    {
        public RenderableBoundGeometry Geom;
        public RenderableBoundCompositeInst Inst;
    }

    public struct RenderableInstanceBatchInst
    {
        public RenderableInstanceBatch Batch;
        public Renderable Renderable;
    }


    public class Renderable : RenderableCacheItem<rmcDrawable>
    {
        // Null means the hierarchy has not been resolved; empty means it was
        // resolved and no external texture dictionaries were found.
        public YtdFile[]? SDtxds;
        public YtdFile[]? HDtxds;
        public int ProjectTextureVersion = -1;
        public bool AllTexturesLoaded = false;
        /// <summary>See Renderer.AddBatches.</summary>
        internal int BatchVersion = -1;

        public RenderableModel[] HDModels = [];
        public RenderableModel[] MedModels = [];
        public RenderableModel[] LowModels = [];
        public RenderableModel[] VlowModels = [];
        public RenderableModel[] AllModels = [];
        //public Dictionary<uint, Texture> TextureDict { get; private set; }
        //public long EmbeddedTextureSize { get; private set; }

        public crSkeletonData? Skeleton { get; set; } = null;
        public bool HasSkeleton;
        public bool HasTransforms;

        private bool hasAnims;
        public bool HasAnims
        {
            get => hasAnims;
            set
            {
                if (hasAnims != value)
                {
                    hasAnims = value;
                    GpuModel?.Report();
                }
            }
        }
        public bool LoopWorldAnimation;
        public double CurrentAnimTime = double.NaN;
        private ClipMapEntry? LastAnimationClip;
        private ClipMapEntry? LastBlendAnimationClip;
        private float LastAnimationBlend = float.NaN;
        private Expression? LastAnimationExpression;
        public YcdFile? ClipDict;
        public ClipMapEntry? ClipMapEntry;
        public ClipMapEntry? BlendClipMapEntry;
        public float AnimationBlend;
        public double BlendAnimationTime = double.NaN;
        public ClipMapEntry? FaceClip;
        private ClipMapEntry? LastFaceClip;
        private readonly ExpressionEvaluator FacialEvaluator = new();
        public string? FacialExpressionError => FacialEvaluator.LastError;
        public Expression? Expression;
        public Dictionary<ushort, RenderableModel> ModelBoneLinks = new();

        public bool EnableRootMotion = false; //used to toggle whether or not to include root motion when playing animations
        public Vector3 RootMotionPosition;
        public Quaternion RootMotionRotation;

        private ClothInstance? cloth;
        public ClothInstance? Cloth
        {
            get => cloth;
            set
            {
                if (cloth != value)
                {
                    cloth = value;
                    GpuModel?.Report();
                }
            }
        }

        internal GpuModel? GpuModel;
        /// <summary>Meshes that move on their own are drawn one by one.</summary>
        internal bool GpuEligible => IsLoaded && !HasAnims && (Cloth == null);


        public RenderableLight[] Lights = [];



        public override void Init(rmcDrawable drawable)
        {
            Key = drawable;

            DataSize = 0;

            var hd = Key.DrawableModels?.High ?? Key.AllModels;
            var med = Key.DrawableModels?.Med;
            var low = Key.DrawableModels?.Low;
            var vlow = Key.DrawableModels?.VLow;
            int totmodels = (hd.Length) + (med?.Length ?? 0) + (low?.Length ?? 0) + (vlow?.Length ?? 0);
            int curmodel = hd.Length;
            AllModels = new RenderableModel[totmodels];
            HDModels = new RenderableModel[hd.Length];
            if (hd != null)
            {
                for (int i = 0; i < hd.Length; i++)
                {
                    HDModels[i] = InitModel(hd[i]);
                    AllModels[i] = HDModels[i];
                }
            }
            if (med != null)
            {
                MedModels = new RenderableModel[med.Length];
                for (int i = 0; i < med.Length; i++)
                {
                    MedModels[i] = InitModel(med[i]);
                    AllModels[curmodel + i] = MedModels[i];
                }
                curmodel += med.Length;
            }
            if (low != null)
            {
                LowModels = new RenderableModel[low.Length];
                for (int i = 0; i < low.Length; i++)
                {
                    LowModels[i] = InitModel(low[i]);
                    AllModels[curmodel + i] = LowModels[i];
                }
                curmodel += low.Length;
            }
            if (vlow != null)
            {
                VlowModels = new RenderableModel[vlow.Length];
                for (int i = 0; i < vlow.Length; i++)
                {
                    VlowModels[i] = InitModel(vlow[i]);
                    AllModels[curmodel + i] = VlowModels[i];
                }
                curmodel += vlow.Length;
            }


            //var sg = Drawable.ShaderGroup;
            //if ((sg != null) && (sg.TextureDictionary != null))
            //{
            //    EmbeddedTextureSize = sg.TextureDictionary.MemoryUsage;
            //    TextureDict = sg.TextureDictionary.GetDictionary();
            //}



            var fd = drawable as FragDrawable;
            var dd = drawable as gtaDrawable;


            bool hasskeleton = false;
            bool hastransforms = false;
            bool hasbones = false;
            var skeleton = drawable.SkeletonData;
            Matrix[]? modeltransforms = null;
            Matrix[]? fragtransforms = null;
            Vector4 fragoffset = Vector4.Zero;
            int fragtransformid = 0;
            crBoneData[]? bones = null;
            bool usepose = false;
            if (skeleton != null)
            {
                hasskeleton = true;
                modeltransforms = skeleton.DefaultTransforms;

                //for fragments, get the default pose from the root fragment...
                if (fd != null)
                {
                    var frag = fd.OwnerFragment;
                    var pose = frag?.BoneTransforms;
                    if ((pose != null) && (pose.Items != null)) //seems to be the default pose
                    {
                        var posebonecount = pose.Items.Length;
                        if ((modeltransforms == null))// || (modeltransforms.Length != posebonecount))
                        {
                            modeltransforms = new Matrix[posebonecount];
                        }
                        var modelbonecount = modeltransforms.Length;
                        var maxbonecount = Math.Min(posebonecount, modelbonecount);
                        for (int i = 0; i < maxbonecount; i++)
                        {
                            var p = pose.Items[i];
                            Vector4 r1 = p.Row1;
                            Vector4 r2 = p.Row2;
                            Vector4 r3 = p.Row3;
                            modeltransforms[i] = new Matrix(r1.X, r2.X, r3.X, 0.0f, r1.Y, r2.Y, r3.Y, 0.0f, r1.Z, r2.Z, r3.Z, 0.0f, r1.W, r2.W, r3.W, 1.0f);
                        }
                        usepose = true;
                    }

                    var phys = fd.OwnerFragmentPhys;
                    if (phys != null)
                    {
                        if (phys.OwnerFragPhysLod != null)
                        {
                            fragtransforms = phys.OwnerFragPhysLod.FragTransforms?.Matrices;
                            fragtransformid = phys.OwnerFragPhysIndex;
                            fragoffset = new Vector4(phys.OwnerFragPhysLod.PositionOffset, 0.0f);


                            switch (phys.BoneTag) //right hand side wheel flip!
                            {
                                //case 27922: //wheel_lf
                                //case 29921: //wheel_lm1
                                //case 29922: //wheel_lm2
                                //case 29923: //wheel_lm3
                                //case 27902: //wheel_lr
                                case 26418: //wheel_rf
                                case 5857:  //wheel_rm1
                                case 5858:  //wheel_rm2
                                case 5859:  //wheel_rm3
                                case 26398: //wheel_rr
                                    if (fragtransforms == null || fragtransformid < 0 || fragtransformid >= fragtransforms.Length) break;
                                    fragtransforms[fragtransformid].M11 = -1;
                                    fragtransforms[fragtransformid].M12 = 0;
                                    fragtransforms[fragtransformid].M13 = 0;
                                    fragtransforms[fragtransformid].M21 = 0;
                                    fragtransforms[fragtransformid].M22 = 1;
                                    fragtransforms[fragtransformid].M23 = 0;
                                    fragtransforms[fragtransformid].M31 = 0;
                                    fragtransforms[fragtransformid].M32 = 0;
                                    fragtransforms[fragtransformid].M33 = -1;
                                    break;
                                default:
                                    break;
                            }

                        }
                    }
                    else if (frag != null)
                    {
                    }
                }

                hastransforms = (modeltransforms != null) || (fragtransforms != null);
                hasbones = ((skeleton.Bones != null) && (skeleton.Bones.Items != null));
                bones = skeleton.Bones?.Items;
            }

            HasSkeleton = hasskeleton;
            HasTransforms = hastransforms;

            Skeleton = skeleton;


            //calculate transforms for the models if there are any. (TODO: move this to a method for re-use...)
            for (int mi = 0; mi < AllModels.Length; mi++)
            {
                var model = AllModels[mi];

                model.UseTransform = hastransforms;
                if (hastransforms)
                {

                    int boneidx = model.BoneIndex;

                    Matrix trans = (modeltransforms != null && boneidx < modeltransforms.Length) ? modeltransforms[boneidx] : Matrix.Identity;
                    crBoneData? bone = (bones != null && boneidx < bones.Length) ? bones[boneidx] : null;

                    if (mi < HDModels.Length) //populate bone links map for hd models
                    {
                        if (bone != null)
                        {
                            if (ModelBoneLinks == null) ModelBoneLinks = new Dictionary<ushort, RenderableModel>();
                            ModelBoneLinks[bone.BoneId] = model;
                        }
                    }



                    if ((fragtransforms != null))// && (fragtransformid < fragtransforms.Length))
                    {
                        if (fragtransformid < fragtransforms.Length)
                        {
                            trans = fragtransforms[fragtransformid];
                            trans.Row4 += fragoffset;
                        }
                        else
                        { }
                    }
                    else if (!usepose) //when using the skeleton's matrices, they need to be transformed by parent
                    {
                        trans.Column4 = Vector4.UnitW;
                        var pinds = skeleton?.ParentIndices ?? [];
                        short parentind = ((boneidx < pinds.Length)) ? pinds[boneidx] : (short)-1;
                        while ((parentind >= 0) && (parentind < pinds.Length))
                        {
                            Matrix ptrans = (modeltransforms != null && parentind < modeltransforms.Length) ? modeltransforms[parentind] : Matrix.Identity;
                            ptrans.Column4 = Vector4.UnitW;
                            trans = Matrix.Multiply(trans, ptrans);
                            parentind = ((parentind < pinds.Length)) ? pinds[parentind] : (short)-1;
                        }
                    }

                    if (model.IsSkinMesh)
                    {
                        model.Transform = Matrix.Identity;
                    }
                    else
                    {
                        model.Transform = trans;
                    }
                }
            }



            var lights = dd?.Lights?.data_items;
            if ((lights == null) && (fd?.OwnerFragment is { } ownerFragment) && (ownerFragment.Drawable == fd))
            {
                lights = ownerFragment.LightAttributes.data_items;
            }
            if (lights != null)
            {
                InitLights(lights);
            }


            UpdateBoneTransforms();

        }

        public void InitLights(CLightAttr[] lights)
        {
            var rlights = new RenderableLight[lights.Length];
            for (int i = 0; i < lights.Length; i++)
            {
                var rlight = new RenderableLight();
                rlight.Owner = this;
                rlight.Init(lights[i]);
                rlights[i] = rlight;
            }
            Lights = rlights;
        }

        private RenderableModel InitModel(grmModel dm)
        {
            var rmodel = new RenderableModel();
            rmodel.Owner = this;
            rmodel.Init(dm);
            DataSize += rmodel.GeometrySize;
            return rmodel;
        }

        public override void Load(Device device)
        {
            if (AllModels != null)
            {
                foreach (var model in AllModels)
                {
                    if (model.Geometries == null) continue;
                    foreach (var geom in model.Geometries)
                    {
                        geom.Load(device);
                    }
                }
            }
            //LastUseTime = DateTime.Now; //reset usage timer
            IsLoaded = true;
        }

        public override void Unload()
        {
            IsLoaded = false;
            GpuModel?.Scene.Release(GpuModel);
            GpuModel = null;
            if (AllModels != null)
            {
                foreach (var model in AllModels)
                {
                    if (model.Geometries == null) continue;
                    foreach (var geom in model.Geometries)
                    {
                        geom.Unload();
                    }
                }
            }
            LoadQueued = false;
        }

        public override string ToString()
        {
            return Key?.ToString() ?? string.Empty;
        }


        public void ResetBoneTransforms()
        {
            if (Skeleton == null) return;
            Skeleton.ResetBoneTransforms();
            UpdateBoneTransforms();
        }
        private void UpdateBoneTransforms()
        {
            if (Skeleton?.Bones?.Items == null) return;

            Skeleton.UpdateBoneTransforms();

            var bones = Skeleton.Bones?.Items;
            var bonetransforms = Skeleton.BoneTransforms;

            var drawbl = Key;
            if (AllModels == null) return;
            for (int i = 0; i < AllModels.Length; i++)
            {
                var model = AllModels[i];
                if (model?.Geometries == null) continue;
                for (int g = 0; g < model.Geometries.Length; g++)
                {
                    var geom = model.Geometries[g];
                    var boneids = geom?.DrawableGeom?.MatrixPalette;
                    if (boneids == null || boneids.Length == 0 || geom == null || bones == null) continue;
                    if (boneids.Length != bones.Length)
                    {
                        var idc = boneids.Length;
                        if (geom.BoneTransforms == null)
                        {
                            geom.BoneTransforms = new Matrix3_s[idc];
                        }
                        for (int b = 0; b < idc; b++)
                        {
                            var id = boneids[b];
                            if (id < bonetransforms.Length)
                            {
                                geom.BoneTransforms[b] = bonetransforms[id];
                                if (id != b)
                                { }
                            }
                            else
                            { }
                        }
                    }
                }
            }

        }



        public void UpdateAnims(double realTime)
        {
            if (ClipMapEntry?.OverridePlayTime ?? false)
            {
                realTime = ClipMapEntry.PlayTime;
            }

            if (CurrentAnimTime == realTime && ReferenceEquals(LastAnimationClip, ClipMapEntry) &&
                ReferenceEquals(LastBlendAnimationClip, BlendClipMapEntry) && LastAnimationBlend == AnimationBlend &&
                ReferenceEquals(LastAnimationExpression, Expression) && ReferenceEquals(LastFaceClip, FaceClip)) return;
            bool hadAnimation = LastAnimationClip != null || LastFaceClip != null || LastAnimationExpression != null;
            LastFaceClip = FaceClip;
            LastAnimationClip = ClipMapEntry;
            LastBlendAnimationClip = BlendClipMapEntry;
            LastAnimationBlend = AnimationBlend;
            LastAnimationExpression = Expression;
            CurrentAnimTime = realTime;

            EnableRootMotion = ClipMapEntry?.EnableRootMotion ?? false;

            if (ClipMapEntry != null || FaceClip != null || Expression != null)
            {
                UpdateAnim(ClipMapEntry); //animate skeleton/models
            }

            if (ClipMapEntry == null && FaceClip == null && Expression == null && hadAnimation) Skeleton?.ResetBoneTransforms();
            UpdateBoneTransforms();

            foreach (var model in HDModels)
            {
                if (model == null) continue;
                foreach (var geom in model.Geometries)
                {
                    if (geom == null) continue;
                    if (geom.ClipMapEntryUV != null)
                    {
                        UpdateAnimUV(geom.ClipMapEntryUV, geom); //animate UVs
                    }
                }
            }

        }
        private void UpdateAnim(ClipMapEntry? cme)
        {
            // Channels absent from the new clip must not retain a previous facial pose.
            if (Skeleton?.BonesSorted is { } poseBones)
                foreach (var bone in poseBones)
                {
                    bone.AnimTranslation = bone.DefaultTranslation;
                    bone.AnimRotation = bone.DefaultRotation;
                    bone.AnimScale = bone.DefaultScale;
                }
            FacialEvaluator.Frame.Clear();
            RootMotionPosition = Vector3.Zero;
            RootMotionRotation = Quaternion.Identity;

            var bodyExpressionClip = cme?.Clip as ClipAnimationExpression;
            var faceExpressionClip = FaceClip?.Clip as ClipAnimationExpression;
            bool captureExpressionInputs = Expression != null || bodyExpressionClip?.Expressions != null || faceExpressionClip?.Expressions != null;

            var bodyTime = GetAnimationTime(cme, LoopWorldAnimation);
            cme?.Clip?.ForEachAnimation(bodyTime,
                (animation, time) => UpdateAnim(animation, time, false, captureExpressionInputs));
            if (bodyExpressionClip?.Expressions != null && Skeleton != null)
                FacialEvaluator.Evaluate(bodyExpressionClip.Expressions, Skeleton, bodyExpressionClip.GetClipTime(bodyTime));

            var blend = Math.Clamp(AnimationBlend, 0.0f, 1.0f);
            var blendBones = Skeleton?.BonesSorted;
            if (BlendClipMapEntry?.Clip != null && blend > 0.0f && blendBones != null)
            {
                var translations = blendBones.Select(x => x.AnimTranslation).ToArray();
                var rotations = blendBones.Select(x => x.AnimRotation).ToArray();
                var scales = blendBones.Select(x => x.AnimScale).ToArray();
                var rootPosition = RootMotionPosition;
                var rootRotation = RootMotionRotation;
                foreach (var bone in blendBones)
                {
                    bone.AnimTranslation = bone.DefaultTranslation;
                    bone.AnimRotation = bone.DefaultRotation;
                    bone.AnimScale = bone.DefaultScale;
                }
                RootMotionPosition = Vector3.Zero;
                RootMotionRotation = Quaternion.Identity;
                var blendTime = double.IsNaN(BlendAnimationTime) ? CurrentAnimTime : BlendAnimationTime;
                BlendClipMapEntry.Clip.ForEachAnimation(blendTime,
                    (animation, time) => UpdateAnim(animation, time, false, false));
                Skeleton?.BlendAnimationPose(translations, rotations, scales, blend);
                RootMotionPosition = Vector3.Lerp(rootPosition, RootMotionPosition, blend);
                RootMotionRotation = Quaternion.Slerp(rootRotation, RootMotionRotation, blend);
            }

            FaceClip?.Clip?.ForEachAnimation(CurrentAnimTime,
                (animation, time) => UpdateAnim(animation, time, true, captureExpressionInputs));
            if (faceExpressionClip?.Expressions != null && Skeleton != null)
                FacialEvaluator.Evaluate(faceExpressionClip.Expressions, Skeleton, faceExpressionClip.GetClipTime(CurrentAnimTime));

            if (Expression != null && Skeleton != null)
                FacialEvaluator.Evaluate(Expression, Skeleton, (float)CurrentAnimTime);

            var bonesmap = Skeleton?.BonesMap;
            var bones = Skeleton?.BonesSorted;
            if (bones != null)
            {
                for (int i = 0; i < bones.Length; i++)
                {
                    var bone = bones[i];
                    var tag = bone.BoneId;
                    switch (bone.BoneId)
                    {
                        case 23639: tag = 58271; break; //RB_L_ThighRoll: SKEL_L_Thigh
                        case 6442:  tag = 51826; break; //RB_R_ThighRoll: SKEL_R_Thigh
                        //case 61007: tag = 61163; break; //RB_L_ForeArmRoll: SKEL_L_Forearm //NOT GOOD
                        //case 5232: tag = 45509; break; //RB_L_ArmRoll: SKEL_L_UpperArm
                    }
                    if ((tag != bone.BoneId) && (tag != bone.Parent?.BoneId))
                    {
                        if ((bonesmap != null) && bonesmap.TryGetValue(tag, out var obone))
                        {
                            bone.AnimRotation = obone.AnimRotation;
                        }
                    }
                }
                for (int i = 0; i < bones.Length; i++)
                {
                    var bone = bones[i];
                    
                    if (EnableRootMotion && (bone.BoneId == 0))
                    {
                        bone.AnimTranslation = RootMotionPosition + RootMotionRotation.Multiply(bone.AnimTranslation);
                        bone.AnimRotation = RootMotionRotation * bone.AnimRotation;
                    }

                    bone.UpdateAnimTransform();
                    bone.UpdateSkinTransform();

                    //update model's transform from animated bone
                    RenderableModel? bmodel = null;
                    ModelBoneLinks?.TryGetValue(bone.BoneId, out bmodel);


                    if (bmodel == null)
                    { continue; }
                    if (bmodel.IsSkinMesh) //don't transform model for skin mesh
                    { continue; }

                    bmodel.Transform = bone.AnimTransform;

                }
            }

        }
        private void UpdateAnim(Animation? anim, float t, bool faceOnly = false, bool captureExpressionInputs = false)
        { 
            if (anim == null)
            { return; }
            if (anim.BoneIds?.data_items == null)
            { return; }
            if (anim.Sequences?.data_items == null)
            { return; }

            bool interpolate = true; //how to know? eg. cs4_14_hickbar_anim shouldn't

            var frame = anim.GetFramePosition(t);

            var skel = Skeleton;
            var bones = skel?.BonesSorted;//.Bones?.Items;//
            if (bones == null)
            { return; }

            Vector4 v;
            Quaternion q;

            for (int i = 0; i < anim.BoneIds.data_items.Length; i++)
            {
                var boneiditem = anim.BoneIds.data_items[i];
                var boneid = boneiditem.BoneId;
                var track = boneiditem.Track;
                if (faceOnly && track is 5 or 6) continue;

                // These are inputs to a YED expression program, not skeletal transforms.
                // The track table lists inputs/outputs; adjacency does not define a direct binding.
                // Applying guessed rotations/translations here distorts eyes and mouths.
                if (captureExpressionInputs)
                {
                    var sample = track is 1 or 6 or 8 or 26 || boneiditem.Type == 1
                        ? anim.EvaluateQuaternion(frame, i, interpolate).ToVector4() : anim.EvaluateVector4(frame, i, interpolate);
                    FacialEvaluator.Frame[(boneid, track)] = sample;
                }
                if (track is 24 or 25 or 26 or 37) continue;

                crBoneData? bone = null;
                skel?.BonesMap?.TryGetValue(boneid, out bone);
                if (bone == null)
                {
                    continue;
                    //skel.BoneTagsMap?.TryGetValue(boneiditem.BoneId, out bone);
                    //if (bone == null)
                    //{ continue; }
                }

                switch (track)
                {
                    case 0: //bone position
                        v = anim.EvaluateVector4(frame, i, interpolate);
                        bone.AnimTranslation = v.XYZ();
                        break;
                    case 1: //bone orientation
                        q = anim.EvaluateQuaternion(frame, i, interpolate);
                        bone.AnimRotation = q;
                        break;
                    case 2: //scale?
                        v = anim.EvaluateVector4(frame, i, interpolate);
                        bone.AnimScale = v.XYZ();
                        break;
                    case 5://root motion vector
                        v = anim.EvaluateVector4(frame, i, interpolate);
                        RootMotionPosition += v.XYZ();
                        break;
                    case 6://quaternion... root rotation
                        q = anim.EvaluateQuaternion(frame, i, interpolate);
                        RootMotionRotation *= q;
                        break;
                    case 7://vector3... (camera position?)
                        break;
                    case 8://quaternion... (camera rotation?)
                        break;
                    case 27:
                    case 50:
                    case 134://single float?
                    case 136:
                    case 137:
                    case 138:
                    case 139:
                    case 140:
                        if (bone.BoneId != 0)
                        { }
                        break;
                    default:
                        if (bone.BoneId != 0)
                        { }
                        break;
                }
            }


        }
        private double GetAnimationTime(ClipMapEntry? entry, bool loop)
        {
            if (entry?.OverridePlayTime == true) return entry.PlayTime;
            var duration = entry?.Clip?.GetDuration() ?? 0;
            // World assets use a shared clock and repeat even without a clip loop flag.
            return loop && duration > 0 ? CurrentAnimTime % duration : CurrentAnimTime;
        }

        private void UpdateAnimUV(ClipMapEntry cme, RenderableGeometry? rgeom = null)
        {
            var clip = cme.Clip;
            if (clip == null) return;
            double clipTime = cme.PlayTime;
            if (!cme.OverridePlayTime)
            {
                float duration = clip.GetDuration();
                double durationMs = Math.Truncate(duration * 1000.0f);
                double timeMs = double.IsFinite(CurrentAnimTime) ? Math.Floor(Math.Max(0, CurrentAnimTime) * 1000.0) : 0;
                if (durationMs > 0)
                {
                    if (timeMs > durationMs) timeMs %= durationMs;
                    float phase = (float)timeMs / (float)durationMs;
                    clipTime = MathF.Floor(phase * duration * 30.0f) * (1.0f / 30.0f);
                }
                else clipTime = 0;
            }
            clip.ForEachAnimation(clipTime,
                (animation, time) => UpdateAnimUV(animation, time, rgeom));

        }
        private void UpdateAnimUV(Animation? anim, float t, RenderableGeometry? rgeom = null)
        {
            if (anim == null)
            { return; }
            if (anim.BoneIds?.data_items == null)
            { return; }
            if (anim.Sequences?.data_items == null)
            { return; }

            var frame = anim.GetFramePosition(t);

            var globalAnimUV0 = new Vector4(1.0f, 0.0f, 0.0f, 0.0f);
            var globalAnimUV1 = new Vector4(0.0f, 1.0f, 0.0f, 0.0f);


            for (int i = 0; i < anim.BoneIds.data_items.Length; i++)
            {
                var boneiditem = anim.BoneIds.data_items[i];
                var track = boneiditem.Track;
                if ((track != 17) && (track != 18))
                { continue; }//17 and 18 would be UV0 and UV1

                // The game interpolates UV channels after quantizing clip time to 30 Hz,
                // including indirect channels. Atlas transitions are authored in the samples.
                var v = anim.EvaluateVector4(frame, i, true);

                switch (track)
                {
                    case 17: globalAnimUV0 = v; break; //could be overwriting values here...
                    case 18: globalAnimUV1 = v; break;
                }
            }

            if (rgeom != null)
            {
                rgeom.globalAnimUV0 = globalAnimUV0;
                rgeom.globalAnimUV1 = globalAnimUV1;
                rgeom.Changed();
            }
            else
            {
                foreach (var model in HDModels) //TODO: figure out which models/geometries this should be applying to!
                {
                    if (model == null) continue;
                    foreach (var geom in model.Geometries)
                    {
                        if (geom == null) continue;
                        if (geom.globalAnimUVEnable)
                        {
                            geom.globalAnimUV0 = globalAnimUV0;
                            geom.globalAnimUV1 = globalAnimUV1;
                            geom.Changed();
                        }
                    }
                }
            }

        }

    }

    public class RenderableModel
    {
        public Renderable? Owner;
        public grmModel? DrawableModel;
        public RenderableGeometry[] Geometries = [];
        public AABB_s[] GeometryBounds = [];
        public long GeometrySize { get; private set; }
        public byte Mask;

        public bool UseTransform;
        public Matrix Transform;

        public int BoneIndex = 0;
        public bool IsSkinMesh = false;

        public void Init(grmModel dmodel)
        {
            Mask = dmodel.Mask;
            IsSkinMesh = (dmodel.Flags & grmModelFlags.MODEL_RELATIVE) != 0;
            BoneIndex = dmodel.MatrixIndex;

            DrawableModel = dmodel;
            long geomcount = dmodel.Geometries.Length;
            Geometries = new RenderableGeometry[geomcount];
            GeometryBounds = new AABB_s[geomcount];

            GeometrySize = 0;
            for (int i = 0; i < geomcount; i++)
            {
                var dgeom = dmodel.Geometries[i];
                var rgeom = new RenderableGeometry();
                rgeom.Init(dgeom);
                rgeom.Owner = this;
                Geometries[i] = rgeom;
                GeometrySize += rgeom.TotalDataSize;

                if ((dmodel.AABBs != null) && (i < dmodel.AABBs.Length))
                {
                    GeometryBounds[i] = dmodel.AABBs[i];
                }
                else
                {
                    //GeometryBounds[i] = new AABB_s();//what to default to?
                }

                if (Owner?.Key is FragDrawable)
                {
                    rgeom.IsFragment = true;
                    rgeom.Changed();
                }
            }


        }

    }

    public class RenderableGeometry
    {
        public RenderableModel? Owner;
        public Buffer? VertexBuffer { get; set; }
        public Buffer? IndexBuffer { get; set; }
        public VertexBufferBinding VBBinding;
        public grmGeometryQB? DrawableGeom;
        public VertexType VertexType { get; set; }
        public int VertexStride { get; set; }
        public int VertexCount { get; set; }
        public int IndexCount { get; set; }
        /// <summary>Of the vertices that were loaded, if these are in a known place.</summary>
        internal VertexBounds? Bounds { get; set; }
        public uint VertexDataSize { get; set; }
        public uint IndexDataSize { get; set; }
        public uint TotalDataSize { get; set; }
        public TextureBase[] Textures = [];
        public Texture?[] TexturesHD = [];
        public RenderableTexture?[] RenderableTextures = [];
        public RenderableTexture?[] RenderableTexturesHD = [];
        public ShaderParamNames[] TextureParamHashes = [];
        public PrimitiveTopology Topology { get; set; }
        public bool IsFragment = false;
        public bool IsEmissive { get; set; } = false;
        public bool EnableWind { get; set; } = false;
        public float HardAlphaBlend { get; set; } = 0.0f;
        public float TreeAlphaScale { get; set; } = 1.0f;
        public float TreeAlphaTest { get; set; } = 0.0f;
        public float useTessellation { get; set; } = 0.0f;
        public float wetnessMultiplier { get; set; } = 0.0f;
        public float bumpiness { get; set; } = 1.0f;
        public Vector4 detailSettings { get; set; } = Vector4.Zero;
        public bool UsePedSpecular { get; private set; }
        public Vector3 specMapIntMask { get; set; } = Vector3.UnitX;
        public float specularIntensityMult { get; set; } = 0.0f;
        public float specularFalloffMult { get; set; } = 100.0f;
        public float specularFresnel { get; set; } = 0.97f;
        public float specular2Factor { get; set; } = 40.0f;
        public Vector4 WeaponSpecularColour { get; set; } = new Vector4(1, 1, 1, 4.7f);
        public float RippleSpeed { get; set; } = 1.0f;
        public float RippleScale { get; set; } = 1.0f;
        public float RippleBumpiness { get; set; } = 1.0f;
        public float heightScale { get; set; } = 0.03f;
        public float heightBias { get; set; } = 0.015f;
        public float heightScale0 { get; set; } = 0.03f;
        public float heightScale1 { get; set; } = 0.03f;
        public float heightScale2 { get; set; } = 0.03f;
        public float heightScale3 { get; set; } = 0.03f;
        public float heightBias0 { get; set; } = 0.015f;
        public float heightBias1 { get; set; } = 0.015f;
        public float heightBias2 { get; set; } = 0.015f;
        public float heightBias3 { get; set; } = 0.015f;
        public Vector4 WindGlobalParams { get; set; } = Vector4.Zero;
        public Vector4 WindOverrideParams { get; set; } = Vector4.One;
        public Vector4 UmGlobalParams { get; set; } = new Vector4(0.025f, 0.020f, 1.000f, 0.500f);
        public Vector4 globalAnimUV0 { get; set; } = new Vector4(1.0f, 0.0f, 0.0f, 0.0f);
        public Vector4 globalAnimUV1 { get; set; } = new Vector4(0.0f, 1.0f, 0.0f, 0.0f);
        public Vector4 DirtDecalMask { get; set; } = Vector4.Zero;
        public bool SpecOnly { get; set; } = false;
        public float WaveOffset { get; set; } = 0; //for terrainfoam
        public float WaterHeight { get; set; } = 0; //for terrainfoam
        public float WaveMovement { get; set; } = 0; //for terrainfoam
        public float HeightOpacity { get; set; } = 0; //for terrainfoam
        public bool HDTextureEnable = true;
        public bool globalAnimUVEnable = false;
        public ClipMapEntry? ClipMapEntryUV;
        public Vector4 HairSpecular = new Vector4(16, 32, 0.1f, 0.15f);
        public Vector4 HairColour = new Vector4(0.1f);
        public Vector4 HairNoiseUV = new Vector4(2, 1, 3, 1);
        public float HairAlphaBias = 1;
        public int HairOrder;
        public bool isHair = false;
        public bool disableRendering = false;
        public bool IsGrassFur = false;
        public uint FurMode { get; set; } = 0;
        public uint FurTintMode { get; set; } = 0;
        public uint FurMaskMode { get; set; } = 0;
        public uint FurLayerCount { get; set; } = 8;
        public float FurLayerCountInv { get; set; } = 0.125f;
        public float FurLength { get; set; } = 0.0f;
        public float FurBumpScale { get; set; } = 5.0f;
        public float FurFadeDistMin { get; set; } = 0.0f;
        public float FurFadeDistMax { get; set; } = 0.0f;
        public float FurFadeShadow { get; set; } = 0.0f;
        public Vector4 FurUVScaling { get; set; } = Vector4.One;
        public Vector4 FurThresholds1 { get; set; } = Vector4.Zero;
        public Vector4 FurThresholds2 { get; set; } = Vector4.Zero;
        public Vector4 FurThresholds3 { get; set; } = Vector4.Zero;
        public Vector4 FurThresholds4 { get; set; } = Vector4.Zero;
        public Vector4 FurShadows1 { get; set; } = Vector4.Zero;
        public Vector4 FurShadows2 { get; set; } = Vector4.Zero;
        public Vector4 FurShadows3 { get; set; } = Vector4.Zero;
        public Vector4 FurShadows4 { get; set; } = Vector4.Zero;

        public Matrix3_s[]? BoneTransforms;

        /// <summary>The GPU scene draws the shadow this frame, for instances that are in it.</summary>
        internal bool OnGpu;
        /// <summary>Of the GPU scene, if it draws anything of this.</summary>
        internal GpuMesh? GpuMesh;

        private int changes;
        internal int Changes => Volatile.Read(ref changes);

        /// <summary>
        /// Has to be called after anything here was written, or the GPU scene keeps drawing what it knows, and also when
        /// other textures were put into the arrays. GpuChangeTests finds the places that forget it.
        /// </summary>
        internal void Changed()
        {
            Interlocked.Increment(ref changes);
            Owner?.Owner?.GpuModel?.Report();
        }

        public static ShaderParamNames[] GetTextureSamplerList()
        {
            return new ShaderParamNames[]
            {
                ShaderParamNames.DiffuseSampler, //base diffuse
                ShaderParamNames.SpecSampler, //base specular
                ShaderParamNames.BumpSampler, //base normal
                ShaderParamNames.TintPaletteSampler, // _pal
                ShaderParamNames.DetailSampler, // ENV_
                ShaderParamNames.FlowSampler, //river _flow
                ShaderParamNames.FogSampler, //river _fog , water slod
                ShaderParamNames.TextureSampler_layer0, //CS_RSN_SL_Road_0007
                ShaderParamNames.BumpSampler_layer0, //CS_RSN_SL_Road_0007_n
                ShaderParamNames.heightMapSamplerLayer0, //nxg_cs_rsn_sl_road_0007_h
                ShaderParamNames.TextureSampler_layer1, //IM_Road_009b
                ShaderParamNames.BumpSampler_layer1, //IM_Road_010b_N
                ShaderParamNames.heightMapSamplerLayer1, //nxg_im_road_010b_h
                ShaderParamNames.TextureSampler_layer2, //IM_Concrete10
                ShaderParamNames.BumpSampler_layer2, //IM_Concrete13_N
                ShaderParamNames.heightMapSamplerLayer2, //nxg_im_concrete13_h
                ShaderParamNames.TextureSampler_layer3, //SC1_RSN_NS_ground_0009
                ShaderParamNames.BumpSampler_layer3, //sc1_rsn_ns_ground_0010_n
                ShaderParamNames.heightMapSamplerLayer3, //nxg_sc1_rsn_ns_ground_0010_b_h
                ShaderParamNames.lookupSampler, //TF_RSN_Msk_CS1_DesHill1, bh1_43_golf_blendmap_04_LOD
                ShaderParamNames.heightSampler, //nxg_prop_tree_palm2_displ_l
                ShaderParamNames.FoamSampler, //bj_beachfoam01_lod, CS_RSN_SL_RiverFoam_01_A_lodCS_RSN_SL_RiverFoam_01_A
                ShaderParamNames.DirtSampler,
                ShaderParamNames.DirtBumpSampler,
                ShaderParamNames.DiffuseSampler2,
                ShaderParamNames.DiffuseSampler3,
                ShaderParamNames.DiffuseHfSampler,
                ShaderParamNames.ComboHeightSamplerFur01,
                ShaderParamNames.ComboHeightSamplerFur23,
                ShaderParamNames.ComboHeightSamplerFur45,
                ShaderParamNames.ComboHeightSamplerFur67,
                ShaderParamNames.StippleSampler,
                ShaderParamNames.FurMaskSampler,
                ShaderParamNames.EnvironmentSampler,
                ShaderParamNames.distanceMapSampler,
                ShaderParamNames.textureSamp,
            };
        }

        public void Init(grmGeometryQB dgeom)
        {
            DrawableGeom = dgeom;
            VertexType = dgeom.VertexData?.VertexType ?? VertexType.Default;
            VertexStride = dgeom.Stride;
            VertexCount = dgeom.VertexCount;
            IndexCount = (int)dgeom.IndexCount;
            VertexDataSize = (uint)(VertexCount * VertexStride);
            IndexDataSize = (uint)(IndexCount * 2); //ushort indices...
            TotalDataSize = VertexDataSize + IndexDataSize;
            Topology = PrimitiveTopology.TriangleList;

            var shader = DrawableGeom.Shader;
            if ((shader != null) && (shader.EntriesBlock != null))
            {
                if (shader.FileName == 3854885487)//{cable.sps}
                {
                    Topology = PrimitiveTopology.LineList;
                }


                var shaderName = shader.Name;
                var shaderFile = shader.FileName;
                UsePedSpecular = PedMaterial.UsesPackedSpecular(shaderFile.Hash);
                if (UsePedSpecular) specularIntensityMult = 0.125f;
                switch (shaderFile.Hash)
                {
                    case 2245870123: //trees_normal_diffspec_tnt.sps
                    case 3334613197: //trees_tnt.sps
                    case 1229591973://{trees_normal_spec_tnt.sps}
                    case 2322653400://{trees.sps}
                    case 3192134330://{trees_normal.sps}
                    case 1224713457://{trees_normal_spec.sps}
                    case 4265705004://{trees_normal_diffspec.sps}
                    case 1581835696://{default_um.sps}
                    case 3326705511://{normal_um.sps}
                    case 3085209681://{normal_spec_um.sps}
                    case 3190732435://{cutout_um.sps}
                    case 748520668://{normal_cutout_um.sps}
                        EnableWind = true;
                        break;
                    case 1332909972://{normal_spec_emissive.sps}
                    case 2072061694://{normal_spec_reflect_emissivenight.sps}
                    case 2635608835://{emissive.sps}
                    case 443538781://{emissive_clip.sps}
                    case 2049580179://{emissive_speclum.sps}
                    case 1193295596://{emissive_tnt.sps}
                    case 1434302180://{emissivenight.sps}
                    case 1897917258://{emissivenight_geomnightonly.sps}
                    case 140448747://{emissivestrong.sps}
                    case 1436689415://{normal_spec_reflect_emissivenight_alpha.sps}
                    case 179247185://{emissive_alpha.sps}
                    case 1314864030://{emissive_alpha_tnt.sps}
                    case 1478174766://{emissive_additive_alpha.sps}
                    case 3733846327://{emissivenight_alpha.sps}
                    case 3174327089://{emissivestrong_alpha.sps}
                    case 3924045432://{glass_emissive.sps}
                    case 837003310://{glass_emissivenight.sps}
                    case 485710087://{glass_emissivenight_alpha.sps}
                    case 2055615352://{glass_emissive_alpha.sps}
                    case 2918136469://{decal_emissive_only.sps}
                    case 2698880237://{decal_emissivenight_only.sps}
                        IsEmissive = true;
                        break;
                    case 3880384844://{decal_spec_only.sps}
                    case 341123999://{decal_normal_only.sps}
                    case 600733812://{decal_amb_only.sps}
                        SpecOnly = true; //this needs more work.
                        break;
                    case 100720695://{ped_hair_spiked.sps}
                        isHair = true;
                        break;
                    case 3333227093://{grass_fur.sps}
                    case 4256676773://{grass_fur_mask.sps}
                        EnableWind = false;
                        IsGrassFur = true;
                        FurMode = 1;
                        FurLayerCount = 8;
                        FurLayerCountInv = 0.125f;
                        FurBumpScale = 5.0f;
                        break;
                }



                var pl = shader.EntriesBlock.Entries;
                var hl = shader.EntriesBlock.NameHashes;
                List<TextureBase> texs = new List<TextureBase>();
                List<ShaderParamNames> phashes = new List<ShaderParamNames>();
                if ((pl != null) && (hl != null))
                {
                    for (int i = 0; (i < pl.Length) && (i < hl.Length); i++)
                    {
                        ShaderParamNames pName = (ShaderParamNames)hl[i];
                        var param = pl[i];
                        if (param.Data is TextureBase texture)
                        {
                            texs.Add(texture);
                            phashes.Add(pName);
                            if (IsGrassFur)
                            {
                                if (pName == ShaderParamNames.DiffuseHfSampler) FurTintMode = 1;
                                if (pName == ShaderParamNames.FurMaskSampler) FurMaskMode = 1;
                            }
                        }

                        if (param.Data is not Vector4 vector) continue;
                        switch (pName)
                        {
                            case ShaderParamNames.anisotropicSpecularExponent:
                                HairSpecular.X = vector.X; HairSpecular.Y = vector.Y;
                                break;
                            case ShaderParamNames.anisotropicSpecularIntensity:
                                HairSpecular.Z = vector.X; HairSpecular.W = vector.Y;
                                break;
                            case ShaderParamNames.anisotropicSpecularColour:
                                HairColour = vector;
                                break;
                            case ShaderParamNames.specularNoiseMapUVScaleFactor:
                                HairNoiseUV = vector;
                                break;
                            case ShaderParamNames.AnisotropicAlphaBias:
                                HairAlphaBias = vector.X;
                                break;
                            case ShaderParamNames.HardAlphaBlend:
                                HardAlphaBlend = (vector).X;
                                break;
                            case ShaderParamNames.AlphaScale:
                                TreeAlphaScale = vector.X;
                                break;
                            case ShaderParamNames.AlphaTest:
                                TreeAlphaTest = vector.X;
                                break;
                            case ShaderParamNames.useTessellation:
                                useTessellation = (vector).X;
                                break;
                            case ShaderParamNames.wetnessMultiplier:
                                wetnessMultiplier = (vector).X;
                                break;
                            case ShaderParamNames.bumpiness: //float
                                bumpiness = (vector).X;
                                if (IsGrassFur) FurBumpScale = (vector).X;
                                break;
                            case ShaderParamNames.detailSettings: //float4
                                detailSettings = vector;
                                break;
                            case ShaderParamNames.specMapIntMask: //float3
                                specMapIntMask = (vector).XYZ();
                                break;
                            case ShaderParamNames.specularIntensityMult: //float
                                specularIntensityMult = (vector).X;
                                break;
                            case ShaderParamNames.specularFalloffMult: //float
                                specularFalloffMult = (vector).X;
                                break;
                            case ShaderParamNames.specularFresnel: //float
                                specularFresnel= (vector).X;
                                break;
                            case ShaderParamNames.specular2Factor:
                                specular2Factor = vector.X;
                                break;
                            case ShaderParamNames.specular2Color:
                                WeaponSpecularColour = new Vector4(vector.XYZ(), WeaponSpecularColour.W);
                                break;
                            case ShaderParamNames.specular2ColorIntensity:
                                WeaponSpecularColour = new Vector4(WeaponSpecularColour.XYZ(), vector.X);
                                break;
                            case ShaderParamNames.WindGlobalParams:
                                WindGlobalParams = (vector);
                                break;
                            case ShaderParamNames.umGlobalOverrideParams:
                                WindOverrideParams = (vector);
                                break;
                            case ShaderParamNames.umGlobalParams:
                                UmGlobalParams = (vector);
                                break;
                            case ShaderParamNames.RippleSpeed:
                                RippleSpeed = (vector).X;
                                break;
                            case ShaderParamNames.RippleScale:
                                RippleScale = (vector).X;
                                break;
                            case ShaderParamNames.RippleBumpiness:
                                RippleBumpiness = (vector).X;
                                break;
                            case ShaderParamNames.heightScale:
                                heightScale = (vector).X;
                                break;
                            case ShaderParamNames.heightBias:
                                heightBias = (vector).X;
                                break;
                            case ShaderParamNames.heightScale0:
                                heightScale0 = (vector).X;
                                break;
                            case ShaderParamNames.heightScale1:
                                heightScale1 = (vector).X;
                                break;
                            case ShaderParamNames.heightScale2:
                                heightScale2 = (vector).X;
                                break;
                            case ShaderParamNames.heightScale3:
                                heightScale3 = (vector).X;
                                break;
                            case ShaderParamNames.heightBias0:
                                heightBias0 = (vector).X;
                                break;
                            case ShaderParamNames.heightBias1:
                                heightBias1 = (vector).X;
                                break;
                            case ShaderParamNames.heightBias2:
                                heightBias2 = (vector).X;
                                break;
                            case ShaderParamNames.heightBias3:
                                heightBias3 = (vector).X;
                                break;
                            case ShaderParamNames.globalAnimUV0:
                                globalAnimUV0 = vector;
                                globalAnimUVEnable = true;
                                break;
                            case ShaderParamNames.globalAnimUV1:
                                globalAnimUV1 = vector;
                                globalAnimUVEnable = true;
                                break;
                            case ShaderParamNames.WaveOffset:
                                WaveOffset = (vector).X;
                                break;
                            case ShaderParamNames.WaterHeight:
                                WaterHeight = (vector).X;
                                break;
                            case ShaderParamNames.WaveMovement:
                                WaveMovement = (vector).X;
                                break;
                            case ShaderParamNames.HeightOpacity:
                                HeightOpacity = (vector).X;
                                break;
                            case ShaderParamNames.DirtDecalMask:
                                DirtDecalMask = (vector);
                                break;
                            case ShaderParamNames.furLayerParams:
                                if (IsGrassFur)
                                {
                                    var flp = vector;
                                    FurLength = flp.X;
                                    FurFadeShadow = flp.W;
                                }
                                break;
                            case ShaderParamNames.furUvScales:
                                if (IsGrassFur) FurUVScaling = vector;
                                break;
                            case ShaderParamNames.furShadow03:
                                if (IsGrassFur) FurShadows1 = vector;
                                break;
                            case ShaderParamNames.furShadow47:
                                if (IsGrassFur) FurShadows2 = vector;
                                break;
                            case ShaderParamNames.furAlphaClip03:
                                if (IsGrassFur) FurThresholds1 = vector;
                                break;
                            case ShaderParamNames.furAlphaClip47:
                                if (IsGrassFur) FurThresholds2 = vector;
                                break;
                            case ShaderParamNames.orderNumber:
                                // Spiked hair uses order 0 for colour and order 1 for its normal cap.
                                HairOrder = (int)vector.X;
                                if (isHair && HairOrder > 1 && HairOrder != 8) disableRendering = true;
                                break;
                        }

                    }
                }
                if (texs.Count > 0)
                {
                    TextureParamHashes = phashes.ToArray();
                    Textures = texs.ToArray();
                    TexturesHD = new Texture[texs.Count];
                    RenderableTextures = new RenderableTexture[texs.Count]; //these will get populated at render time.
                    RenderableTexturesHD = new RenderableTexture[texs.Count]; //these will get populated at render time.
                }
            }
            Changed();

        }

        public void Load(Device device)
        {

            if (DrawableGeom?.VertexData?.Data is not { Length: > 0 } vertexBytes) return;
            Bounds = VertexBounds.Get(vertexBytes, VertexStride, DrawableGeom.IndexBuffer?.Indices, VertexType is VertexType.PNCH2 or VertexType.PCCH2H4);
            VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, vertexBytes);

            //object v = DrawableGeom.VertexData.Vertices;
            //switch (VertexType)
            //{
            //    case VertexType.Default:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypeDefault[]);
            //        break; //P,N,C,T
            //    case VertexType.DefaultEx:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypeDefaultEx[]);
            //        break; //P,N,C,T,Ext
            //    case VertexType.PNCCT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCCT[]);
            //        break;
            //    case VertexType.PNCCTTTT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCCTTTT[]);
            //        break;
            //    case VertexType.PCCNCCTTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePCCNCCTTX[]);
            //        break;
            //    case VertexType.PCCNCCT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePCCNCCT[]);
            //        break;
            //    case VertexType.PNCTTTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCTTTX[]);
            //        break;
            //    case VertexType.PNCTTTX_2:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCTTTX_2[]);
            //        break;
            //    case VertexType.PNCTTTX_3:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCTTTX_3[]);
            //        break;
            //    case VertexType.PNCTTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCTTX[]);
            //        break;
            //    case VertexType.PNCCTTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCCTTX[]);
            //        break;
            //    case VertexType.PNCCTTX_2:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCCTTX_2[]);
            //        break;
            //    case VertexType.PNCCTTTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCCTTTX[]);
            //        break;
            //    case VertexType.PCCNCCTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePCCNCCTX[]);
            //        break;
            //    case VertexType.PCCNCTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePCCNCTX[]);
            //        break;
            //    case VertexType.PCCNCT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePCCNCT[]);
            //        break;
            //    case VertexType.PNCCTT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCCTT[]);
            //        break;
            //    case VertexType.PNCCTX:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNCCTX[]);
            //        break;
            //    case VertexType.PTT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePTT[]);
            //        break;
            //    case VertexType.PNC:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePNC[]);
            //        break;
            //    case VertexType.PCT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePCT[]);
            //        break;
            //    case VertexType.PT:
            //        VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, v as VertexTypePT[]);
            //        break;
            //    default:
            //        break;
            //}
            if (VertexBuffer != null)
            {
                VBBinding = new VertexBufferBinding(VertexBuffer, VertexStride, 0);
            }

            if (DrawableGeom.IndexBuffer != null)
            {
                IndexBuffer = Buffer.Create(device, BindFlags.IndexBuffer, DrawableGeom.IndexBuffer.Indices);
            }
            Changed();
        }

        public void Unload()
        {
            if (VertexBuffer != null)
            {
                VBBinding.Buffer = null;
                VertexBuffer.Dispose();
                VertexBuffer = null;
            }
            if (IndexBuffer != null)
            {
                IndexBuffer.Dispose();
                IndexBuffer = null;
            }
            //DrawableGeom = null;

            if (RenderableTextures != null)
            {
                for (int i = 0; i < RenderableTextures.Length; i++)
                {
                    RenderableTextures[i] = null;
                }
                RenderableTextures = [];
            }
            if (RenderableTexturesHD != null)
            {
                for (int i = 0; i < RenderableTexturesHD.Length; i++)
                {
                    RenderableTexturesHD[i] = null;
                }
                RenderableTexturesHD = [];
            }
            Changed();
        }

        public void Render(DeviceContext context)
        {
            if ((VertexBuffer == null) || (IndexBuffer == null))
            {
                return;
            }

            context.InputAssembler.PrimitiveTopology = Topology;
            context.InputAssembler.SetVertexBuffers(0, VBBinding);
            context.InputAssembler.SetIndexBuffer(IndexBuffer, CodeWalker.Rendering.Direct3D12.Format.R16_UInt, 0);

            context.DrawIndexed(IndexCount, 0, 0);
        }

        public void RenderInstanced(DeviceContext context, int instCount)
        {
            if (SetBuffers(context))
            {
                context.DrawIndexedInstanced(IndexCount, instCount, 0, 0, 0);
            }
        }

        /// <summary>The same with a count that only the GPU knows.</summary>
        internal bool RenderIndirect(DeviceContext context, Buffer arguments, int offset)
        {
            return SetBuffers(context) && context.DrawIndexedIndirect(arguments, offset);
        }

        private bool SetBuffers(DeviceContext context)
        {
            if ((VertexBuffer == null) || (IndexBuffer == null))
            {
                return false;
            }

            context.InputAssembler.PrimitiveTopology = Topology;
            context.InputAssembler.SetVertexBuffers(0, VBBinding);
            context.InputAssembler.SetIndexBuffer(IndexBuffer, CodeWalker.Rendering.Direct3D12.Format.R16_UInt, 0);
            return true;
        }

    }

    public class RenderableTexture : RenderableCacheItem<Texture>
    {
        public uint Hash { get; private set; }
        public string Name { get; private set; } = string.Empty;
        public Texture2D? Texture2D { get; set; }
        public ShaderResourceView? ShaderResourceView { get; set; }
        /// <summary>Nothing of it is transparent, as far as that is known.</summary>
        internal bool IsSolid { get; set; }

        // The models that the GPU scene draws with this, with the number of places where they do. The content thread loads
        // textures, and nobody looks at each model in each frame to find out.
        private readonly Dictionary<GpuModel, int> users = [];

        internal void AddUser(GpuModel model)
        {
            lock (users)
            {
                CollectionsMarshal.GetValueRefOrAddDefault(users, model, out _)++;
            }
        }

        internal void RemoveUser(GpuModel model)
        {
            lock (users)
            {
                if (--CollectionsMarshal.GetValueRefOrAddDefault(users, model, out _) <= 0)
                {
                    users.Remove(model);
                }
            }
        }

        internal void GetUsers(List<GpuModel> result)
        {
            lock (users)
            {
                result.AddRange(users.Keys);
            }
        }

        private void ReportToUsers()
        {
            lock (users)
            {
                foreach (var model in users.Keys)
                {
                    model.Report();
                }
            }
        }


        public override void Init(Texture tex)
        {
            Key = tex;

            if ((Key != null) && (Key.Data != null) && (Key.Data.FullData != null))
            {
                DataSize = Key.Data.FullData.Length;
            }

        }

        public override void Load(Device device)
        {
            LoadTexture(device);
            ReportToUsers(); //when all is written
        }

        private void LoadTexture(Device device)
        {
            if ((Key != null) && (Key.Data != null) && (Key.Data.FullData != null) && (Key.Data.FullData.Length > 0) && (Key.Width > 0) && (Key.Height > 0) && (Key.Levels > 0))
            {
                try
                {
                    using (var stream = DataStream.Create(Key.Data.FullData, true, false))
                    {

                        var format = TextureFormats.GetDXGIFormat(Key.Format);
                        var width = Key.Width;
                        var height = Key.Height;
                        int mips = Key.Levels;
                        int rowpitch, slicepitch;
                        var totlength = Key.Data.FullData.Length;
                        int pxsize = TextureFormats.ByteSize(Key.Format); // CodeWalker.Rendering.Direct3D12.FormatHelper.SizeOfInBytes(desc.Format);

                        //get databoxes for mips
                        int offset = 0;
                        int level = 1;
                        List<DataBox> boxes = new List<DataBox>();
                        for (int i = 0; i < mips; i++)
                        {
                            if (offset >= totlength) break; //only load as many mips as there are..

                            var mipw = Math.Max(1, width / level);
                            var miph = Math.Max(1, height / level);

                            TextureFormats.ComputePitch(format, mipw, miph, out rowpitch, out slicepitch, 0);
                            if (slicepitch <= 0) break;
                            if (offset + slicepitch > totlength) break; //avoid reading past end of buffer
                            var mipbox = new DataBox(stream.DataPointer + offset, rowpitch, slicepitch);
                            boxes.Add(mipbox);

                            offset += slicepitch;
                            level *= 2;
                        }
                        mips = boxes.Count;

                        if (mips <= 0)
                        {
                            IsLoaded = true;
                            return;
                        }


                        //single mip..
                        //TextureFormats.ComputePitch(format, width, height, out rowpitch, out slicepitch, 0);
                        //var box = new DataBox(stream.DataPointer, rowpitch, slicepitch);


                        var desc = new Texture2DDescription()
                        {
                            ArraySize = 1,
                            BindFlags = BindFlags.ShaderResource,
                            CpuAccessFlags = CpuAccessFlags.None,
                            Format = format,
                            Height = Key.Height,
                            MipLevels = mips,//Texture.Levels,
                            OptionFlags = ResourceOptionFlags.None,
                            SampleDescription = new CodeWalker.Rendering.Direct3D12.SampleDescription(1, 0),
                            Usage = ResourceUsage.Default,
                            Width = Key.Width
                        };


                        try
                        {
                            //Texture2D = new Texture2D(device, desc, new[] { box }); //single mip
                            Texture2D = new Texture2D(device, desc, boxes.ToArray()); //multiple mips
                            IsSolid = TextureFormats.IsSolid(format, Key.Data.FullData.AsSpan(0, offset)); //whoever sees the view may ask
                            ShaderResourceView = new ShaderResourceView(device, Texture2D);
                        }
                        catch //(Exception ex)
                        {
                            //string str = ex.ToString(); //todo: don't fail silently..
                        }
                    }
                }
                catch
                {
                    //swallow unsupported-format/overflow errors from texture load to prevent content-thread crash
                }
            }


            //LastUseTime = DateTime.Now; //reset usage timer
            IsLoaded = true;
        }

        public void SetVSResource(DeviceContext context, int slot)
        {
            context.VertexShader.SetShaderResource(slot, ShaderResourceView);
            //LastUseTime = DateTime.Now;
        }
        public void SetPSResource(DeviceContext context, int slot)
        {
            context.PixelShader.SetShaderResource(slot, ShaderResourceView);
            //LastUseTime = DateTime.Now;
        }

        public override void Unload()
        {
            IsLoaded = false;
            if (ShaderResourceView != null)
            {
                ShaderResourceView.Dispose();
                ShaderResourceView = null;
            }
            if (Texture2D != null)
            {
                Texture2D.Dispose();
                Texture2D = null;
            }
            LoadQueued = false;
            ReportToUsers();
        }

        public override string ToString()
        {
            return Key?.ToString() ?? base.ToString() ?? string.Empty;
        }
    }

    public class RenderableLight
    {
        public CLightAttr? OwnerLight;
        public Renderable? Owner;
        public crBoneData? Bone;
        public Vector3 Position;
        public Vector3 Colour;
        public Vector3 Direction;
        public Vector3 TangentX;
        public Vector3 TangentY;
        public LightType Type;
        public float Intensity;
        public float Falloff;
        public float FalloffExponent;
        public float ConeInnerAngle;
        public float ConeOuterAngle;
        public Vector3 CapsuleExtent;
        public Vector3 CullingPlaneNormal;
        public float CullingPlaneOffset;
        public uint TimeFlags;
        public uint Flags;
        public MetaHash TextureHash;
        public Texture? ProjectedTexture;
        public RenderableTexture? RenderableProjectedTexture;

        public bool IsActive(float hour)
        {
            var flags = (OwnerLight?.TimeFlags ?? TimeFlags) & 0x00FFFFFFu;
            return flags == 0 || (flags & (1u << ((int)hour % 24))) != 0;
        }

        public void Init(CLightAttr l)
        {
            OwnerLight = l;
            var pos = l.Position;
            var dir = l.Direction;
            var tan = l.Tangent;
            var bones = Owner?.Skeleton?.BonesMap;
            bones?.TryGetValue(unchecked((ushort)l.BoneTag), out Bone);
            Position = pos;
            Colour = new Vector3(l.ColorR, l.ColorG, l.ColorB) * (2.0f * l.Intensity  / 255.0f);
            Direction = dir;
            TangentX = tan;
            TangentY = Vector3.Normalize(Vector3.Cross(l.Direction, TangentX));
            Type = l.Type;
            Intensity = l.Intensity;
            Falloff = l.Falloff;
            FalloffExponent = l.FalloffExponent;
            //clamped as in CLightSource::SetSpotlight - outer >90 deg folds the cone volume inside out
            var outer = Math.Clamp(l.ConeOuterAngle, 1.0f, 89.0f);
            ConeInnerAngle = Math.Max(Math.Min(l.ConeInnerAngle, outer - 1.0f), 1.0f) * 0.01745329f;
            ConeOuterAngle = outer * 0.01745329f; //pi/180
            CapsuleExtent = l.Extents;
            CullingPlaneNormal = l.CullingPlaneNormal;
            CullingPlaneOffset = l.CullingPlaneOffset;
            TimeFlags = l.TimeFlags;
            Flags = l.Flags;
            if (TextureHash != l.ProjectedTextureKey)
            {
                ProjectedTexture = null;
                RenderableProjectedTexture = null;
            }
            TextureHash = l.ProjectedTextureKey;
        }
    }


    public class RenderableInstanceBatch : RenderableCacheItem<YmapGrassInstanceBatch>
    {
        public rage__fwGrassInstanceListDef__InstanceData[] GrassInstanceData { get; set; } = [];
        public GpuSBuffer<rage__fwGrassInstanceListDef__InstanceData>? GrassInstanceBuffer { get; set; }
        public int InstanceCount { get; set; }
        public Vector3 AABBMin { get; set; }
        public Vector3 AABBMax { get; set; }
        public Vector3 Position { get; set; }
        public Vector3 CamRel { get; set; }

        public override void Init(YmapGrassInstanceBatch batch)
        {
            Key = batch;
            if (batch.Instances == null)
            {
                return;
            }

            InstanceCount = batch.Instances.Length;

            DataSize = (InstanceCount * 16);

            GrassInstanceData = batch.Instances;

        }

        public override void Load(Device device)
        {
            if (Key != null)
            {
                AABBMin = Key.AABBMin;
                AABBMax = Key.AABBMax;
                Position = Key.Position;
            }
            if ((GrassInstanceData != null) && (GrassInstanceData.Length > 0))
            {
                GrassInstanceBuffer = new GpuSBuffer<rage__fwGrassInstanceListDef__InstanceData>(device, GrassInstanceData);
            }
            //LastUseTime = DateTime.Now; //reset usage timer
            IsLoaded = true;
        }

        public override void Unload()
        {
            IsLoaded = false;
            if (GrassInstanceBuffer != null)
            {
                GrassInstanceBuffer.Dispose();
                GrassInstanceBuffer = null;
            }
            LoadQueued = false;
        }
    }


    public class RenderableLODLights : RenderableCacheItem<YmapFile>
    {
        public struct LODLight
        {
            public Vector3 Position;
            public uint Colour;
            public Vector3 Direction;
            public uint TimeAndStateFlags;
            public Vector4 TangentX;
            public Vector4 TangentY;
            public float Falloff;
            public float FalloffExponent;
            public float InnerAngle;//for cone
            public float OuterAngleOrCapExt;//outer angle for cone, cap extent for capsule
        }

        /// <summary>The lights of one type, in the order of the file. Those that are off have no hours.</summary>
        internal sealed class Group(LightType type, LODLight[] lights, YmapLODLight[] owners)
        {
            private const uint Hours = 0xFFFFFF;
            private const int FlagsOffset = 28;

            public readonly LightType Type = type;
            public readonly LODLight[] Lights = lights;
            public GpuSBuffer<LODLight>? Buffer { get; private set; }

            public static uint GetFlags(YmapLODLight light)
            {
                return light.Enabled ? light.TimeAndStateFlags : light.TimeAndStateFlags & ~Hours;
            }

            public void Load(Device device)
            {
                Buffer ??= new GpuSBuffer<LODLight>(device, Lights);
            }

            /// <summary>Writes the flags that are not those of the file any more. Has to come before the lights are drawn in a frame.</summary>
            public void UpdateEnabled(Device device)
            {
                var ranges = new List<(int Offset, int Size)>();
                for (int i = 0; i < Lights.Length; i++)
                {
                    var flags = GetFlags(owners[i]);
                    if (Lights[i].TimeAndStateFlags != flags)
                    {
                        Lights[i].TimeAndStateFlags = flags;
                        ranges.Add((i * 80 + FlagsOffset, sizeof(uint)));
                    }
                }
                if (ranges.Count > 64)
                {
                    var start = ranges[0].Offset;
                    ranges = [(start, ranges[^1].Offset + sizeof(uint) - start)];
                }
                device.QueueUpdate(Buffer!.Buffer!.BufferCore, MemoryMarshal.AsBytes(Lights.AsSpan()), CollectionsMarshal.AsSpan(ranges));
            }

            public void Unload()
            {
                Buffer?.Dispose();
                Buffer = null;
            }
        }

        private readonly Lock loading = new(); //an update on the render thread may meet the content thread
        private YmapLODLight[]? source;

        /// <summary>In the order in which they are drawn.</summary>
        internal Group[] Groups { get; private set; } = [];


        public override void Init(YmapFile key)
        {
            Key = key;

            var ll = key.LODLights;
            var dll = key.Parent?.DistantLODLights;
            var lights = (dll != null) ? ll?.LodLights : null;

            var groups = new List<Group>();
            foreach (var type in new[] { LightType.Point, LightType.Spot, LightType.Capsule })
            {
                var owners = lights?.Where(l => l.Type == type).ToArray() ?? [];
                if (owners.Length > 0)
                {
                    groups.Add(new Group(type, Array.ConvertAll(owners, GetLight), owners));
                }
            }

            lock (loading)
            {
                IsLoaded = false;
                foreach (var group in Groups)
                {
                    group.Unload();
                }
                Groups = [.. groups];
                source = lights;
                DataSize = groups.Sum(group => group.Lights.Length) * 80;
            }
        }

        private static LODLight GetLight(YmapLODLight l)
        {
            var light = new LODLight();
            light.Position = l.Position;
            light.Colour = (uint)l.Colour.ToBgra();
            light.Direction = l.Direction;
            light.TimeAndStateFlags = Group.GetFlags(l);
            light.TangentX = new Vector4(l.TangentX, 0.0f);
            light.TangentY = new Vector4(l.TangentY, 0.0f);
            light.Falloff = l.Falloff;
            light.FalloffExponent = l.FalloffExponent;
            light.InnerAngle = l.ConeInnerAngle * 0.012319971f; //pi/255
            light.OuterAngleOrCapExt = l.ConeOuterAngleOrCapExt * ((l.Type == LightType.Capsule) ? 0.25f : 0.012319971f); //pi/255
            return light;
        }

        /// <summary>Turns lights on and off as they are in the file now. Those that are off stay in their place.</summary>
        /// <returns>False if that is not enough, and they have to be made again.</returns>
        internal bool UpdateEnabled(Device device)
        {
            if (!IsLoaded || !ReferenceEquals(source, Key.LODLights?.LodLights))
            {
                return false;
            }
            foreach (var group in Groups)
            {
                group.UpdateEnabled(device);
            }
            return true;
        }

        public override void Load(Device device)
        {
            lock (loading)
            {
                foreach (var group in Groups)
                {
                    group.Load(device);
                }
                IsLoaded = true;
            }
        }

        public override void Unload()
        {
            lock (loading)
            {
                IsLoaded = false;
                foreach (var group in Groups)
                {
                    group.Unload();
                }
            }
        }
    }

    public class RenderableDistantLODLights : RenderableCacheItem<YmapDistantLODLights>
    {
        public struct DistLODLight
        {
            public Vector3 Position;
            public uint Colour;
        }

        private DistLODLight[] InstanceData { get; set; } = [];
        public GpuSBuffer<DistLODLight>? InstanceBuffer { get; set; }
        public int InstanceCount { get; set; }
        public ushort Category { get; set; }
        public ushort NumStreetLights { get; set; }
        public RenderableTexture? Texture { get; set; }

        public override void Init(YmapDistantLODLights key)
        {
            Key = key;
            if ((key.positions == null) || (key.colours == null))
            {
                return;
            }

            InstanceCount = Math.Min(key.positions.Length, key.colours.Length);

            DataSize = InstanceCount * 16;

            InstanceData = new DistLODLight[InstanceCount];
            for (int i = 0; i < InstanceCount; i++)
            {
                InstanceData[i].Position = key.positions[i].ToVector3();
                InstanceData[i].Colour = key.colours[i];
            }

            Category = key.CDistantLODLight.category;
            NumStreetLights = key.CDistantLODLight.numStreetLights;

        }

        public override void Load(Device device)
        {
            if ((InstanceData != null) && (InstanceData.Length > 0))
            {
                InstanceBuffer = new GpuSBuffer<DistLODLight>(device, InstanceData);
            }
            //LastUseTime = DateTime.Now; //reset usage timer
            IsLoaded = true;
        }

        public override void Unload()
        {
            IsLoaded = false;
            if (InstanceBuffer != null)
            {
                InstanceBuffer.Dispose();
                InstanceBuffer = null;
            }
        }

    }


    public class RenderablePathBatch : RenderableCacheItem<BasePathData>
    {
        public int VertexStride { get { return 16; } }

        public EditorVertex[] PathVertices = [];
        public int PathVertexCount { get; set; }
        public Buffer? PathVertexBuffer { get; set; }
        public VertexBufferBinding PathVBBinding;

        public EditorVertex[] TriangleVertices = [];
        public int TriangleVertexCount { get; set; }
        public Buffer? TriangleVertexBuffer { get; set; }
        public VertexBufferBinding TriangleVBBinding;

        public Vector4[] Nodes = [];
        public GpuSBuffer<Vector4>? NodeBuffer { get; set; }

        public override void Init(BasePathData key)
        {
            Key = key;

            DataSize = 0;
            PathVertices = key.GetPathVertices();
            if (PathVertices != null)
            {
                PathVertexCount = PathVertices.Length;
                DataSize = PathVertices.Length * VertexStride;
            }

            TriangleVertices = key.GetTriangleVertices();
            if (TriangleVertices != null)
            {
                TriangleVertexCount = TriangleVertices.Length;
                DataSize += TriangleVertices.Length * VertexStride;
            }

            Nodes = key.GetNodePositions();
            if (Nodes != null)
            {
                DataSize += Nodes.Length * 16;//sizeof(Vector4)
            }

        }

        public override void Load(Device device)
        {
            if ((PathVertices != null) && (PathVertices.Length > 0))
            {
                PathVertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, PathVertices);
                if (PathVertexBuffer != null)
                {
                    PathVBBinding = new VertexBufferBinding(PathVertexBuffer, VertexStride, 0);
                }
            }

            if ((TriangleVertices != null) && (TriangleVertices.Length > 0))
            {
                TriangleVertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, TriangleVertices);
                if (TriangleVertexBuffer != null)
                {
                    TriangleVBBinding = new VertexBufferBinding(TriangleVertexBuffer, VertexStride, 0);
                }
            }

            if ((Nodes != null) && (Nodes.Length > 0))
            {
                NodeBuffer = new GpuSBuffer<Vector4>(device, Nodes);
            }

            //LastUseTime = DateTime.Now; //reset usage timer
            IsLoaded = true;
        }

        public override void Unload()
        {
            IsLoaded = false;
            if (PathVertexBuffer != null)
            {
                PathVBBinding.Buffer = null;
                PathVertexBuffer.Dispose();
                PathVertexBuffer = null;
            }
            if (TriangleVertexBuffer != null)
            {
                TriangleVBBinding.Buffer = null;
                TriangleVertexBuffer.Dispose();
                TriangleVertexBuffer = null;
            }
            if (NodeBuffer != null)
            {
                NodeBuffer.Dispose();
                NodeBuffer = null;
            }
        }
    }


    public class RenderableWaterQuad : RenderableCacheItem<WaterQuad>
    {
        public VertexTypePCT[] Vertices = [];
        public uint[] Indices = [];
        public int IndexCount { get; set; }
        public int VertexCount { get; set; }
        public int VertexStride { get; set; } = 24;
        public Buffer? VertexBuffer { get; set; }
        public Buffer? IndexBuffer { get; set; }
        public VertexBufferBinding VBBinding;
        public Vector3 CamRel { get; set; } //verts are in world space, so camrel should just be -campos
        public Vector3 Scale { get; set; } = Vector3.One;

        public override void Init(WaterQuad key)
        {
            Key = key;

            float sx = key.maxX - key.minX;
            float sy = key.maxY - key.minY;
            float z = key.z ?? throw new ArgumentException("Water quad must have a height.", nameof(key));

            VertexCount = 4;
            Vertices = new VertexTypePCT[4];
            Vertices[0].Position = new Vector3(key.minX, key.minY, z);
            Vertices[0].Texcoord = new Vector2(0.0f, 0.0f);
            Vertices[0].Colour = (uint)new Color4(key.a1 / 255.0f).ToRgba();
            Vertices[1].Position = new Vector3(key.maxX, key.minY, z);
            Vertices[1].Texcoord = new Vector2(sx, 0.0f);
            Vertices[1].Colour = (uint)new Color4(key.a2 / 255.0f).ToRgba();
            Vertices[2].Position = new Vector3(key.minX, key.maxY, z);
            Vertices[2].Texcoord = new Vector2(0.0f, sy);
            Vertices[2].Colour = (uint)new Color4(key.a3 / 255.0f).ToRgba();
            Vertices[3].Position = new Vector3(key.maxX, key.maxY, z);
            Vertices[3].Texcoord = new Vector2(sx, sy);
            Vertices[3].Colour = (uint)new Color4(key.a4 / 255.0f).ToRgba();

            if (key.Type == 0)
            {
                IndexCount = 6;
                Indices = new uint[6];
                Indices[0] = 0;
                Indices[1] = 2;
                Indices[2] = 1;
                Indices[3] = 1;
                Indices[4] = 2;
                Indices[5] = 3;
            }
            else
            {
                IndexCount = 3;
                Indices = new uint[3];
                switch (key.Type)
                {
                    case 1:
                        Indices[0] = 0;
                        Indices[1] = 1;
                        Indices[2] = 2;
                        break;
                    case 2:
                        Indices[0] = 0;
                        Indices[1] = 3;
                        Indices[2] = 2;
                        break;
                    case 3:
                        Indices[0] = 1;
                        Indices[1] = 3;
                        Indices[2] = 2;
                        break;
                    case 4:
                        Indices[0] = 0;
                        Indices[1] = 1;
                        Indices[2] = 3;
                        break;
                    default:
                        break;//shouldn't ever get here...
                }
            }

            DataSize = VertexCount * VertexStride + IndexCount * 4;
        }

        public override void Load(Device device)
        {
            if ((Vertices != null) && (Vertices.Length > 0))
            {
                VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, Vertices);
                if (VertexBuffer != null)
                {
                    VBBinding = new VertexBufferBinding(VertexBuffer, VertexStride, 0);
                }
            }
            if ((Indices != null) && (Indices.Length > 0))
            {
                IndexBuffer = Buffer.Create(device, BindFlags.IndexBuffer, Indices);
            }
            //LastUseTime = DateTime.Now; //reset usage timer
            IsLoaded = true;
        }

        public override void Unload()
        {
            IsLoaded = false;
            if (VertexBuffer != null)
            {
                VBBinding.Buffer = null;
                VertexBuffer.Dispose();
                VertexBuffer = null;
            }
            if (IndexBuffer != null)
            {
                IndexBuffer.Dispose();
                IndexBuffer = null;
            }
            LoadQueued = false;
        }

        public void Render(DeviceContext context)
        {
            if ((VertexBuffer == null) || (IndexBuffer == null))
            {
                return;
            }

            context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            context.InputAssembler.SetVertexBuffers(0, VBBinding);
            context.InputAssembler.SetIndexBuffer(IndexBuffer, CodeWalker.Rendering.Direct3D12.Format.R32_UInt, 0);

            context.DrawIndexed(IndexCount, 0, 0);
        }

    }


    public class RenderableBoundComposite : RenderableCacheItem<Bounds>
    {
        public RenderableBoundGeometry[] Geometries = [];


        public override void Init(Bounds bound)
        {
            Key = bound;

            if (bound is BoundComposite boundcomp)
            {
                InitBoundComp(boundcomp);
            }
            else
            {
                var rgeom = new RenderableBoundGeometry(this);
                var xform = Matrix.Identity;
                if (bound is BoundBox boundbox)
                {
                    rgeom.Init(boundbox, ref xform);
                }
                else if (bound is BoundSphere boundsph)
                {
                    rgeom.Init(boundsph, ref xform);
                }
                else if (bound is BoundCylinder boundcyl)
                {
                    rgeom.Init(boundcyl, ref xform);
                }
                else if (bound is BoundCapsule boundcap)
                {
                    rgeom.Init(boundcap, ref xform);
                }
                else if (bound is BoundDisc boundisc)
                {
                    rgeom.Init(boundisc, ref xform);
                }
                else
                { }

                Geometries = new[] { rgeom };
                DataSize = 64;//just a guesstimate
            }
        }

        private void InitBoundComp(BoundComposite bound)
        { 
            if (bound.Children == null)
            {
                return;
            }

            RenderableBoundGeometry[] geoms = new RenderableBoundGeometry[bound.Children.data_items.Length];
            long dsize = 0;
            for (int i = 0; i < bound.Children.data_items.Length; i++)
            {
                var rgeom = new RenderableBoundGeometry(this);
                var child = bound.Children.data_items[i];
                var xform = (child != null) ? child.Transform : Matrix.Identity;
                if (child is BoundGeometry bgeom)
                {
                    rgeom.Init(bgeom);
                }
                else if (child is BoundCapsule bcap)
                {
                    rgeom.Init(bcap, ref xform);
                }
                else if (child is BoundSphere bsph)
                {
                    rgeom.Init(bsph, ref xform);
                }
                else if (child is BoundBox bbox)
                {
                    rgeom.Init(bbox, ref xform);
                }
                else if (child is BoundCylinder bcyl)
                {
                    rgeom.Init(bcyl, ref xform);
                }
                else if (child is BoundDisc bdisc)
                {
                    rgeom.Init(bdisc, ref xform);
                }
                else if (child != null)
                { }
                if (rgeom.Initialised)
                {
                    geoms[i] = rgeom;
                    dsize += rgeom.TotalDataSize;
                }
            }

            Geometries = geoms;

            DataSize = dsize;

        }

        public override void Load(Device device)
        {
            if (Geometries != null)
            {
                foreach (var geom in Geometries)
                {
                    if (geom == null) continue;
                    geom.Load(device);
                }
            }
            //LastUseTime = DateTime.Now; //reset usage timer
            IsLoaded = true;
        }

        public override void Unload()
        {
            IsLoaded = false;
            if (Geometries != null)
            {
                foreach (var geom in Geometries)
                {
                    if (geom == null) continue;
                    geom.Unload();
                }
            }
            LoadQueued = false;
        }

        public override string ToString()
        {
            return Key?.ToString() ?? string.Empty;
        }
    }

    public class RenderableBoundGeometry
    {
        public RenderableBoundComposite Owner;
        public Buffer? VertexBuffer { get; set; }
        //public Buffer? IndexBuffer { get; set; }
        public VertexBufferBinding VBBinding;
        public VertexType VertexType { get; set; } = VertexType.Default;
        public int VertexStride { get; set; } = 36;
        public int VertexCount { get; set; } = 0;
        public uint VertexDataSize { get; set; } = 0;
        public uint TotalDataSize { get; set; } = 0;
        public VertexTypeDefault[] Vertices { get; set; } = [];

        public RenderableBox[] Boxes { get; set; } = [];
        public RenderableSphere[] Spheres { get; set; } = [];
        public RenderableCapsule[] Capsules { get; set; } = [];
        public RenderableCylinder[] Cylinders { get; set; } = [];
        public GpuSBuffer<RenderableBox>? BoxBuffer { get; set; }
        public GpuSBuffer<RenderableSphere>? SphereBuffer { get; set; }
        public GpuSBuffer<RenderableCapsule>? CapsuleBuffer { get; set; }
        public GpuSBuffer<RenderableCylinder>? CylinderBuffer { get; set; }


        public Bounds? Bound;
        public BoundGeometry? BoundGeom;
        public Vector3 CenterGeom;
        public Vector3 BBMin;
        public Vector3 BBMax;
        public Vector3 BBOffset = Vector3.Zero;
        public Quaternion BBOrientation = Quaternion.Identity;

        public bool Initialised = false;


        public RenderableBoundGeometry(RenderableBoundComposite owner)
        {
            Owner = owner;
        }

        public void Init(BoundGeometry bgeom)
        {
            Bound = bgeom;
            BoundGeom = bgeom;
            CenterGeom = bgeom.CenterGeom;
            BBMin = bgeom.BoxMin;
            BBMax = bgeom.BoxMax;

            if ((bgeom.Polygons == null) || (bgeom.Vertices == null))
            {
                return;
            }

            //Vector3 vbox = (bgeom.BoxMax - bgeom.BoxMin);
            //var verts = bgeom.Vertices;
            //int vertcount = bgeom.Vertices.Length;

            int rvertcount = 0, curvert = 0;
            int rboxcount = 0, curbox = 0;
            int rspherecount = 0, cursphere = 0;
            int rcapsulecount = 0, curcapsule = 0;
            int rcylindercount = 0, curcylinder = 0;
            for (int i = 0; i < bgeom.Polygons.Length; i++)
            {
                if (bgeom.Polygons[i] == null) continue;
                var type = bgeom.Polygons[i].Type;
                switch(type)
                {
                    case BoundPolygonType.Triangle: rvertcount += 3;
                        break;
                    case BoundPolygonType.Sphere: rspherecount++;
                        break;
                    case BoundPolygonType.Capsule: rcapsulecount++;
                        break;
                    case BoundPolygonType.Box: rboxcount++;
                        break;
                    case BoundPolygonType.Cylinder: rcylindercount++;
                        break;
                }
            }

            VertexTypeDefault[] rverts = new VertexTypeDefault[rvertcount];
            RenderableBox[] rboxes = new RenderableBox[rboxcount];
            RenderableSphere[] rspheres = new RenderableSphere[rspherecount];
            RenderableCapsule[] rcapsules = new RenderableCapsule[rcapsulecount];
            RenderableCylinder[] rcylinders = new RenderableCylinder[rcylindercount];
            for (int i = 0; i < bgeom.Polygons.Length; i++)
            {
                var poly = bgeom.Polygons[i];
                if (poly == null) continue;
                BoundMaterial_s mat = poly.Material;
                Color color = BoundsMaterialTypes.GetMaterialColour(mat.Type);
                Vector3 p1, p2, p3, p4, a1, n1;//, n2, n3, p5, p7, p8;
                Vector3 norm = Vector3.Zero;
                uint colour = (uint)color.ToRgba();
                switch (poly.Type)
                {
                    case BoundPolygonType.Triangle:
                        var ptri = (BoundPolygonTriangle)poly;
                        p1 = bgeom.GetVertex(ptri.VertexIndex1);
                        p2 = bgeom.GetVertex(ptri.VertexIndex2);
                        p3 = bgeom.GetVertex(ptri.VertexIndex3);
                        n1 = Vector3.Normalize(Vector3.Cross(p2 - p1, p3 - p1));
                        AddVertex(p1, n1, colour, rverts, ref curvert);
                        AddVertex(p2, n1, colour, rverts, ref curvert);
                        AddVertex(p3, n1, colour, rverts, ref curvert);
                        break;
                    case BoundPolygonType.Sphere:
                        var psph = (BoundPolygonSphere)poly;
                        rspheres[cursphere].Center = bgeom.GetVertex(psph.CenterIndex);
                        rspheres[cursphere].Radius = psph.Radius;// * 0.5f;//diameter?
                        rspheres[cursphere].Colour = colour;
                        cursphere++;
                        break;
                    case BoundPolygonType.Capsule:
                        var bcap = (BoundPolygonCapsule)poly;
                        p1 = bgeom.GetVertex(bcap.EndIndex0);
                        p2 = bgeom.GetVertex(bcap.EndIndex1);
                        a1 = p2 - p1;
                        n1 = Vector3.Normalize(a1);
                        p3 = Vector3.Normalize(n1.GetPerpVec());
                        //p4 = Vector3.Normalize(Vector3.Cross(n1, p3));
                        Quaternion q1 = Quaternion.Invert(Quaternion.LookAtRH(Vector3.Zero, p3, n1));
                        rcapsules[curcapsule].Point1 = p1;
                        rcapsules[curcapsule].Orientation = q1;
                        rcapsules[curcapsule].Length = a1.Length();
                        rcapsules[curcapsule].Radius = bcap.Radius;// * 0.5f;//diameter?
                        rcapsules[curcapsule].Colour = colour;
                        curcapsule++;
                        break;
                    case BoundPolygonType.Box:  //(...only 4 inds... = diagonal corners)
                        var pbox = (BoundPolygonBox)poly;
                        p1 = bgeom.GetVertex(pbox.VertexIndex0);
                        p2 = bgeom.GetVertex(pbox.VertexIndex1);
                        p3 = bgeom.GetVertex(pbox.VertexIndex2);
                        p4 = bgeom.GetVertex(pbox.VertexIndex3);
                        a1 = ((p3 + p4) - (p1 + p2)) * 0.5f;
                        p2 = p1 + a1;
                        p3 = p3 - a1;
                        p4 = p4 - a1;
                        rboxes[curbox].Corner = p1;
                        rboxes[curbox].Edge1 = (p2 - p1);
                        rboxes[curbox].Edge2 = (p3 - p1);
                        rboxes[curbox].Edge3 = (p4 - p1);
                        rboxes[curbox].Colour = colour;
                        curbox++;
                        break;
                    case BoundPolygonType.Cylinder:
                        var pcyl = (BoundPolygonCylinder)poly;
                        p1 = bgeom.GetVertex(pcyl.EndIndex0);
                        p2 = bgeom.GetVertex(pcyl.EndIndex1);
                        a1 = p2 - p1;
                        n1 = Vector3.Normalize(a1);
                        p3 = Vector3.Normalize(n1.GetPerpVec());
                        //p4 = Vector3.Normalize(Vector3.Cross(n1, p3));
                        Quaternion q2 = Quaternion.Invert(Quaternion.LookAtRH(Vector3.Zero, p3, n1));
                        rcylinders[curcylinder].Point1 = p1;
                        rcylinders[curcylinder].Orientation = q2;
                        rcylinders[curcylinder].Length = a1.Length();
                        rcylinders[curcylinder].Radius = pcyl.Radius;
                        rcylinders[curcylinder].Colour = colour;
                        curcylinder++;
                        break;
                    default:
                        break;
                }


            }

            Vertices = rverts ?? [];
            VertexCount = (rverts!=null) ? rverts.Length : 0;

            Boxes = rboxes ?? [];
            Spheres = rspheres ?? [];
            Capsules = rcapsules ?? [];
            Cylinders = rcylinders ?? [];

            VertexDataSize = (uint)(VertexCount * VertexStride);
            TotalDataSize = VertexDataSize;

            Initialised = true;
        }
        public void Init(BoundCapsule bcap, ref Matrix xform)
        {
            Matrix rmat = xform;
            rmat.TranslationVector = Vector3.Zero;

            Bound = bcap;
            BBMin = bcap.BoxMin;
            BBMax = bcap.BoxMax;
            BBOffset = xform.TranslationVector;
            BBOrientation = Quaternion.RotationMatrix(rmat);

            var mat = (BoundsMaterialType)bcap.MaterialIndex;
            var colourf = BoundsMaterialTypes.GetMaterialColour(mat);
            var colour = (uint)colourf.ToRgba();

            float extent = bcap.SphereRadius - bcap.Margin;

            var rcap = new RenderableCapsule();
            rcap.Colour = colour;
            rcap.Point1 = Vector3.TransformCoordinate(bcap.SphereCenter - new Vector3(0, extent, 0), xform);
            rcap.Orientation = BBOrientation;
            rcap.Length = extent * 2.0f;
            rcap.Radius = bcap.Margin;

            Capsules = new[] { rcap };

            Initialised = true;
        }
        public void Init(BoundSphere bsph, ref Matrix xform)
        {
            Bound = bsph;
            BBMin = bsph.BoxMin;
            BBMax = bsph.BoxMax;
            BBOffset = xform.TranslationVector;

            var mat = (BoundsMaterialType)bsph.MaterialIndex;
            var colourf = BoundsMaterialTypes.GetMaterialColour(mat);
            var colour = (uint)colourf.ToRgba();

            var rsph = new RenderableSphere();
            rsph.Colour = colour;
            rsph.Center = Vector3.TransformCoordinate(bsph.SphereCenter, xform);
            rsph.Radius = bsph.SphereRadius;

            Spheres = new[] { rsph };

            Initialised = true;
        }
        public void Init(BoundBox bbox, ref Matrix xform)
        {
            Matrix rmat = xform;
            rmat.TranslationVector = Vector3.Zero;

            Bound = bbox;
            BBMin = bbox.BoxMin;
            BBMax = bbox.BoxMax;
            BBOffset = xform.TranslationVector;
            BBOrientation = Quaternion.RotationMatrix(rmat);

            var mat = (BoundsMaterialType)bbox.MaterialIndex;
            var colourf = BoundsMaterialTypes.GetMaterialColour(mat);
            var colour = (uint)colourf.ToRgba();

            var extent = (bbox.BoxMax - bbox.BoxMin).Abs();

            var rbox = new RenderableBox();
            rbox.Colour = colour;
            rbox.Corner = Vector3.TransformCoordinate(bbox.BoxMin, xform);
            rbox.Edge1 = Vector3.TransformNormal(new Vector3(extent.X, 0, 0), xform);
            rbox.Edge2 = Vector3.TransformNormal(new Vector3(0, extent.Y, 0), xform);
            rbox.Edge3 = Vector3.TransformNormal(new Vector3(0, 0, extent.Z), xform);

            Boxes = new[] { rbox };

            Initialised = true;
        }
        public void Init(BoundCylinder bcyl, ref Matrix xform)
        {
            Matrix rmat = xform;
            rmat.TranslationVector = Vector3.Zero;

            Bound = bcyl;
            BBMin = bcyl.BoxMin;
            BBMax = bcyl.BoxMax;
            BBOffset = xform.TranslationVector;
            BBOrientation = Quaternion.RotationMatrix(rmat);

            var mat = (BoundsMaterialType)bcyl.MaterialIndex;
            var colourf = BoundsMaterialTypes.GetMaterialColour(mat);
            var colour = (uint)colourf.ToRgba();

            var extent = (bcyl.BoxMax - bcyl.BoxMin).Abs();
            var length = extent.Y;
            var radius = extent.X * 0.5f;

            var rcyl = new RenderableCylinder();
            rcyl.Colour = colour;
            rcyl.Point1 = Vector3.TransformCoordinate(bcyl.SphereCenter - new Vector3(0, length * 0.5f, 0), xform);
            rcyl.Orientation = BBOrientation;
            rcyl.Length = length;
            rcyl.Radius = radius;

            Cylinders = new[] { rcyl };

            Initialised = true;
        }
        public void Init(BoundDisc bdisc, ref Matrix xform)
        {
            Matrix rmat = xform;
            rmat.TranslationVector = Vector3.Zero;

            Bound = bdisc;
            BBMin = bdisc.BoxMin;
            BBMax = bdisc.BoxMax;
            BBOffset = xform.TranslationVector;
            BBOrientation = Quaternion.LookAtLH(Vector3.Zero, Vector3.UnitX, Vector3.UnitZ) * Quaternion.RotationMatrix(rmat);

            var mat = (BoundsMaterialType)bdisc.MaterialIndex;
            var colourf = BoundsMaterialTypes.GetMaterialColour(mat);
            var colour = (uint)colourf.ToRgba();

            var rcyl = new RenderableCylinder();
            rcyl.Colour = colour;
            rcyl.Point1 = Vector3.TransformCoordinate(bdisc.SphereCenter - new Vector3(bdisc.Margin, 0, 0), xform);
            rcyl.Orientation = BBOrientation;
            rcyl.Length = bdisc.Margin * 2.0f;
            rcyl.Radius = bdisc.SphereRadius;

            Cylinders = new[] { rcyl };

            Initialised = true;
        }


        private ushort AddVertex(Vector3 pos, Vector3 norm, uint colour, List<VertexTypeDefault> list)
        {
            VertexTypeDefault v = new VertexTypeDefault();
            v.Position = pos;
            v.Normal = norm;
            v.Colour = colour;
            v.Texcoord = Vector2.Zero;
            var rv = list.Count;
            list.Add(v);
            return (ushort)rv;
        }
        private void AddVertex(Vector3 pos, Vector3 norm, uint colour, VertexTypeDefault[] arr, ref int index)
        {
            arr[index].Position = pos;
            arr[index].Normal = norm;
            arr[index].Colour = colour;
            arr[index].Texcoord = Vector2.Zero;
            index++;
        }


        public void Load(Device device)
        {
            //if (Vertices.Length == 0) return; //nothing to see here..

            if ((Vertices != null) && (Vertices.Length > 0))
            {
                VertexBuffer = Buffer.Create(device, BindFlags.VertexBuffer, Vertices);
                if (VertexBuffer != null)
                {
                    VBBinding = new VertexBufferBinding(VertexBuffer, VertexStride, 0);
                }
                //IndexBuffer = Buffer.Create(device, BindFlags.IndexBuffer, Indices);
            }

            if ((Boxes != null) && (Boxes.Length > 0))
            {
                BoxBuffer = new GpuSBuffer<RenderableBox>(device, Boxes);
            }
            if ((Spheres != null) && (Spheres.Length > 0))
            {
                SphereBuffer = new GpuSBuffer<RenderableSphere>(device, Spheres);
            }
            if ((Capsules != null) && (Capsules.Length > 0))
            {
                CapsuleBuffer = new GpuSBuffer<RenderableCapsule>(device, Capsules);
            }
            if ((Cylinders != null) && (Cylinders.Length > 0))
            {
                CylinderBuffer = new GpuSBuffer<RenderableCylinder>(device, Cylinders);
            }

        }

        public void Unload()
        {


            if (VertexBuffer != null)
            {
                VBBinding.Buffer = null;
                VertexBuffer.Dispose();
                VertexBuffer = null;
            }
            //if (IndexBuffer != null)
            //{
            //    IndexBuffer.Dispose();
            //    IndexBuffer = null;
            //}
            //BoundGeom = null;

            if (BoxBuffer != null)
            {
                BoxBuffer.Dispose();
                BoxBuffer = null;
            }
            if (SphereBuffer != null)
            {
                SphereBuffer.Dispose();
                SphereBuffer = null;
            }
            if (CapsuleBuffer != null)
            {
                CapsuleBuffer.Dispose();
                CapsuleBuffer = null;
            }
            if (CylinderBuffer != null)
            {
                CylinderBuffer.Dispose();
                CylinderBuffer = null;
            }
        }

        public void RenderTriangles(DeviceContext context)
        {
            if ((VertexBuffer == null))// || (IndexBuffer == null))
            {
                return;
            }

            //Owner.LastUseTime = DateTime.Now; //cache timer reset


            context.InputAssembler.PrimitiveTopology = PrimitiveTopology.TriangleList;
            context.InputAssembler.SetVertexBuffers(0, VBBinding);
            context.InputAssembler.SetIndexBuffer(null, CodeWalker.Rendering.Direct3D12.Format.R16_UInt, 0);
            //context.InputAssembler.SetIndexBuffer(IndexBuffer, CodeWalker.Rendering.Direct3D12.Format.R16_UInt, 0);

            context.Draw(VertexCount, 0);

        }

    }

    public struct RenderableBox
    {
        public Vector3 Corner { get; set; }
        public uint Colour { get; set; }
        public Vector3 Edge1 { get; set; }
        public float Pad1 { get; set; }
        public Vector3 Edge2 { get; set; }
        public float Pad2 { get; set; }
        public Vector3 Edge3 { get; set; }
        public float Pad3 { get; set; }
    }
    public struct RenderableSphere
    {
        public Vector3 Center { get; set; }
        public float Radius { get; set; }
        public Vector3 Pad0 { get; set; }
        public uint Colour { get; set; }
    }
    public struct RenderableCapsule
    {
        public Vector3 Point1 { get; set; }
        public float Radius { get; set; }
        public Quaternion Orientation { get; set; }
        public float Length { get; set; }
        public uint Colour { get; set; }
        public float Pad0 { get; set; }
        public float Pad1 { get; set; }
    }
    public struct RenderableCylinder
    {
        public Vector3 Point1 { get; set; }
        public float Radius { get; set; }
        public Quaternion Orientation { get; set; }
        public float Length { get; set; }
        public uint Colour { get; set; }
        public float Pad0 { get; set; }
        public float Pad1 { get; set; }
    }


    public struct RenderableEntity
    {
        public YmapEntityDef Entity;
        public Renderable Renderable;
    }


}
