/// <summary>Adapts authored mip chains and legacy pixel formats to Borealis runtime upload constraints.</summary>
static class TextureMipUpload
{
	// Borealis.Gpu maps A8/I8 to R8Unorm and IA88 to RG8Unorm without Source channel swizzles
	// (leaving alpha = 1.0 on A8/IA88 particle sprites), and maps RGB888/BGR888/16-bit/ABGR/ARGB
	// to Format.Unknown (drawing transparent placeholders). Expand those formats to RGBA8888 at upload.
	// For BC formats, the runtime uploader leaves sub-4x4 mips uninitialized, so stop at complete blocks.
	internal static (ImageFormat Format, int MipCount, byte[] Data) Prepare(
		int width, int height, ImageFormat format, int mipCount, int surfaceCount, byte[] data )
	{
		if ( TryExpandToRgba8888( format, data, out var expanded ) )
			return (ImageFormat.RGBA8888, mipCount, expanded);

		var bytesPerBlock = format switch
		{
			ImageFormat.DXT1 or ImageFormat.DXT1_ONEBITALPHA or ImageFormat.ATI1N => 8,
			ImageFormat.DXT3 or ImageFormat.DXT5 or ImageFormat.ATI2N or ImageFormat.BC6H or ImageFormat.BC7 => 16,
			_ => 0
		};
		if ( bytesPerBlock == 0 || width < 4 || height < 4 ) return (format, mipCount, data);
		var retained = 1;
		while ( retained < mipCount && (width >> retained) >= 4 && (height >> retained) >= 4 ) retained++;
		if ( retained == mipCount ) return (format, mipCount, data);
		var skippedBytes = 0;
		for ( var level = retained; level < mipCount; level++ )
		{
			var mipWidth = Math.Max( 1, width >> level );
			var mipHeight = Math.Max( 1, height >> level );
			skippedBytes = checked(skippedBytes + Math.Max( 1, (mipWidth + 3) / 4 )
				* Math.Max( 1, (mipHeight + 3) / 4 ) * bytesPerBlock * surfaceCount);
		}
		return (format, retained, data.AsSpan( skippedBytes ).ToArray());
	}

	static bool TryExpandToRgba8888( ImageFormat format, byte[] src, out byte[] dst )
	{
		dst = null;
		if ( src is null || src.Length == 0 ) return false;
		var bpp = format switch
		{
			ImageFormat.A8 or ImageFormat.I8 => 1,
			ImageFormat.IA88 or ImageFormat.RGB565 or ImageFormat.BGR565
				or ImageFormat.BGRA4444 or ImageFormat.BGRA5551 or ImageFormat.BGRX5551 => 2,
			ImageFormat.RGB888 or ImageFormat.BGR888 => 3,
			ImageFormat.ABGR8888 or ImageFormat.ARGB8888 => 4,
			_ => 0
		};
		if ( bpp == 0 || src.Length % bpp != 0 ) return false;

		var pixels = src.Length / bpp;
		dst = new byte[checked(pixels * 4)];
		switch ( format )
		{
			case ImageFormat.A8:
				for ( var i = 0; i < pixels; i++ )
				{
					var o = i * 4;
					dst[o] = 255; dst[o + 1] = 255; dst[o + 2] = 255; dst[o + 3] = src[i];
				}
				return true;
			case ImageFormat.I8:
				for ( var i = 0; i < pixels; i++ )
				{
					var v = src[i]; var o = i * 4;
					dst[o] = v; dst[o + 1] = v; dst[o + 2] = v; dst[o + 3] = 255;
				}
				return true;
			case ImageFormat.IA88:
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 2; var o = i * 4; var v = src[s];
					dst[o] = v; dst[o + 1] = v; dst[o + 2] = v; dst[o + 3] = src[s + 1];
				}
				return true;
			case ImageFormat.RGB888:
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 3; var o = i * 4;
					dst[o] = src[s]; dst[o + 1] = src[s + 1]; dst[o + 2] = src[s + 2]; dst[o + 3] = 255;
				}
				return true;
			case ImageFormat.BGR888:
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 3; var o = i * 4;
					dst[o] = src[s + 2]; dst[o + 1] = src[s + 1]; dst[o + 2] = src[s]; dst[o + 3] = 255;
				}
				return true;
			case ImageFormat.ABGR8888:
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 4;
					dst[s] = src[s + 3]; dst[s + 1] = src[s + 2]; dst[s + 2] = src[s + 1]; dst[s + 3] = src[s];
				}
				return true;
			case ImageFormat.ARGB8888:
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 4;
					dst[s] = src[s + 1]; dst[s + 1] = src[s + 2]; dst[s + 2] = src[s + 3]; dst[s + 3] = src[s];
				}
				return true;
			case ImageFormat.BGR565:
			case ImageFormat.RGB565:
				var swapRb = format == ImageFormat.RGB565;
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 2; var o = i * 4;
					var p = src[s] | (src[s + 1] << 8);
					var hi5 = (byte)((((p >> 11) & 31) * 255 + 15) / 31);
					var g6 = (byte)((((p >> 5) & 63) * 255 + 31) / 63);
					var lo5 = (byte)(((p & 31) * 255 + 15) / 31);
					dst[o] = swapRb ? lo5 : hi5; dst[o + 1] = g6; dst[o + 2] = swapRb ? hi5 : lo5; dst[o + 3] = 255;
				}
				return true;
			case ImageFormat.BGRA4444:
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 2; var o = i * 4;
					var p = src[s] | (src[s + 1] << 8);
					dst[o] = (byte)(((p >> 8) & 15) * 17);
					dst[o + 1] = (byte)(((p >> 4) & 15) * 17);
					dst[o + 2] = (byte)((p & 15) * 17);
					dst[o + 3] = (byte)(((p >> 12) & 15) * 17);
				}
				return true;
			case ImageFormat.BGRA5551:
			case ImageFormat.BGRX5551:
				var hasAlpha = format == ImageFormat.BGRA5551;
				for ( var i = 0; i < pixels; i++ )
				{
					var s = i * 2; var o = i * 4;
					var p = src[s] | (src[s + 1] << 8);
					dst[o] = (byte)((((p >> 10) & 31) * 255 + 15) / 31);
					dst[o + 1] = (byte)((((p >> 5) & 31) * 255 + 15) / 31);
					dst[o + 2] = (byte)(((p & 31) * 255 + 15) / 31);
					dst[o + 3] = hasAlpha && (p & 0x8000) == 0 ? (byte)0 : (byte)255;
				}
				return true;
			default:
				dst = null;
				return false;
		}
	}
}
