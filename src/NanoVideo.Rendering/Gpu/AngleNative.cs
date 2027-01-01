using System.Runtime.InteropServices;

namespace NanoVideo.Rendering;

internal static class AngleNative
{
    private const string ANGLE = "av_libglesv2";
    private const string RENDERING = "nanovideo_rendering";

    [DllImport(RENDERING)]
    internal static extern nint nv_d3d_device(uint vendor, out uint selected, out uint id, out ulong luid);
    [DllImport(RENDERING)]
    internal static extern nint nv_d3d_texture(nint device, int width, int height, int format);
    [DllImport(RENDERING)]
    internal static extern nint nv_d3d_import(nint target, nint texture);
    [DllImport(ANGLE, EntryPoint = "EGL_CreateDeviceANGLE")]
    internal static extern nint eglCreateDeviceANGLE(int type, nint device, nint attributes);
    [DllImport(ANGLE, EntryPoint = "EGL_ReleaseDeviceANGLE")]
    internal static extern int eglReleaseDeviceANGLE(nint device);
    [DllImport(ANGLE, EntryPoint = "EGL_GetPlatformDisplayEXT")]
    internal static extern nint eglGetPlatformDisplayEXT(int platform, nint device, nint attributes);
    [DllImport(ANGLE, EntryPoint = "EGL_Initialize")]
    internal static extern int eglInitialize(nint display, out int major, out int minor);
    [DllImport(ANGLE, EntryPoint = "EGL_ChooseConfig")]
    internal static extern int eglChooseConfig(nint display, int[] attributes, out nint config, int count, out int found);
    [DllImport(ANGLE, EntryPoint = "EGL_CreateContext")]
    internal static extern nint eglCreateContext(nint display, nint config, nint shared, int[] attributes);
    [DllImport(ANGLE, EntryPoint = "EGL_MakeCurrent")]
    internal static extern int eglMakeCurrent(nint display, nint draw, nint read, nint context);
    [DllImport(ANGLE, EntryPoint = "EGL_DestroyContext")]
    internal static extern int eglDestroyContext(nint display, nint context);
    [DllImport(ANGLE, EntryPoint = "EGL_Terminate")]
    internal static extern int eglTerminate(nint display);
    [DllImport(ANGLE, EntryPoint = "EGL_GetProcAddress")]
    internal static extern nint eglGetProcAddress(string name);
    [DllImport(ANGLE, EntryPoint = "EGL_GetCurrentDisplay")]
    internal static extern nint eglGetCurrentDisplay();
    [DllImport(ANGLE, EntryPoint = "EGL_GetCurrentContext")]
    internal static extern nint eglGetCurrentContext();
    [DllImport(ANGLE, EntryPoint = "EGL_GetCurrentSurface")]
    internal static extern nint eglGetCurrentSurface(int surface);
    [DllImport(ANGLE, EntryPoint = "EGL_QueryDisplayAttribEXT")]
    internal static extern int eglQueryDisplayAttribEXT(nint display, int attribute, out nint value);
    [DllImport(ANGLE, EntryPoint = "EGL_QueryDeviceAttribEXT")]
    internal static extern int eglQueryDeviceAttribEXT(nint device, int attribute, out nint value);
    [DllImport(ANGLE, EntryPoint = "EGL_CreateImageKHR")]
    internal static extern nint eglCreateImageKHR(nint display, nint context, int target, nint buffer, int[] attributes);
    [DllImport(ANGLE, EntryPoint = "EGL_DestroyImageKHR")]
    internal static extern int eglDestroyImageKHR(nint display, nint image);
    [DllImport(ANGLE, EntryPoint = "EGL_GetError")]
    internal static extern int eglGetError();
    [DllImport(ANGLE, EntryPoint = "GL_EGLImageTargetTexture2DOES")]
    internal static extern void glEGLImageTargetTexture2DOES(int target, nint image);
    [DllImport(ANGLE, EntryPoint = "GL_GenTextures")]
    internal static extern void glGenTextures(int count, out uint id);
    [DllImport(ANGLE, EntryPoint = "GL_BindTexture")]
    internal static extern void glBindTexture(int target, uint id);
    [DllImport(ANGLE, EntryPoint = "GL_DeleteTextures")]
    internal static extern void glDeleteTextures(int count, ref uint id);
    [DllImport(ANGLE, EntryPoint = "GL_GetError")]
    internal static extern int glGetError();
}
