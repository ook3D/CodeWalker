using System;
using System.Runtime.InteropServices;
using Vortice.D3DCompiler;
using Vortice.Direct3D12;
using Vortice.Direct3D12.Shader;

namespace CodeWalker.GameFiles
{

    public static class FxcParser
    {

        public static bool ParseShader(FxcShader shader)
        {
            try
            {
                using var reflection = Compiler.Reflect<ID3D12ShaderReflection>(shader.ByteCode);
                uint version = reflection.Description.Version;

                switch ((ShaderVersionType)(version >> 16))
                {
                    case ShaderVersionType.VertexShader:
                    case ShaderVersionType.PixelShader:
                    case ShaderVersionType.GeometryShader:
                        //VersionMajor = br.ReadByte();//4,5 //appears to be shader model version
                        //VersionMinor = br.ReadByte(); //perhaps shader minor version
                        break;
                    default:
                        shader.VersionMajor = (byte)((version >> 4) & 0xF);
                        shader.VersionMinor = (byte)(version & 0xF);
                        break;
                }

                shader.Disassembly = Disassemble(shader.ByteCode);

            }
            catch (Exception ex)
            {
                shader.LastError += ex.ToString() + "\r\n";
                return false;
            }

            return true;
        }

        private static unsafe string Disassemble(byte[] bytecode)
        {
            fixed (byte* data = bytecode)
            {
                using var text = Compiler.Disassemble((IntPtr)data, (uint)bytecode.Length, DisasmFlags.None, string.Empty);
                return Marshal.PtrToStringAnsi(text.BufferPointer) ?? string.Empty;
            }
        }

    }

}
