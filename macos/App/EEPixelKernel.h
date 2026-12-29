#pragma once
#include <algorithm>
#include <array>
#include <cstdint>
#include <cstddef>
#include <vector>

namespace EEPixel {
constexpr size_t limit = 1500 * 1000; // output pixels per display

// Let ScreenCaptureKit downsample before the CPU sees a frame. Keep an
// integral block size even on Retina displays with an odd backing size.
struct Size { size_t width = 0, height = 0; };
inline Size reduced(size_t w, size_t h, int block) {
    if (!w || !h || w>32768 || h>32768 || (block && block!=4 && block!=6)) return {};
    if (!block) block = h>=1900 ? 3 : 2;
    for (;; ++block) {
        Size s{(w+block-1)/block,(h+block-1)/block};
        if (s.width*s.height<=limit) return s;
    }
}

// Match the generated 5-bit lookup table and ordered dithering in the
// Windows sample (src/Samples/Pixel.txt). The table is shared by all displays.
inline auto makePalette() {
    constexpr int colors[] = {
        0x080A14,0x101321,0x181C30,0x23283D,0x30364C,0x41495F,0x535D73,0x68738A,
        0x808BA0,0x9DA7B9,0xBBC4D2,0xD6DCE5,0xEBEFF3,0xFFF8E8,0xFFFFFF,0x21172F,
        0x382346,0x50305F,0x70448A,0x9660B1,0xB785D0,0xDEADE8,0xFFDBF5,0x32192D,
        0x56203A,0x802740,0xAC3445,0xD74648,0xF36556,0xFF8872,0xFFB09B,0xFFD5BC,
        0x39201E,0x5A3023,0x814528,0xAA5D2D,0xDB7935,0xF89D43,0xFFC35B,0xFFE187,
        0xFFF2B6,0x30301E,0x50522B,0x747535,0x999C42,0xBDC958,0xDDF180,0x19342B,
        0x20533D,0x287650,0x339B60,0x4CC575,0x7AE49A,0xB1F5BE,0x0D2931,0x10434B,
        0x15616A,0x1D8588,0x2BA9A1,0x4CCFC1,0x80E9DC,0xC2FFF1,0x101D3B,0x172F58,
        0x20477E,0x2C61A6,0x397DD1,0x539CF0,0x78BCFF,0xADDAFF,0xD8F1FF,0x252052,
        0x39327C,0x5147AC,0x7064D8,0x9789F5,0xC0B3FF,0x481D44,0x76285F,0xA63A7B,
        0xD95196,0xF779B6,0xFFACD4,0x171717,0x282828,0x3C3C3C,0x555555,0x707070,
        0x909090,0xAAAAAA,0xC8C8C8,0xE4E4E4,
    };
    std::array<uint32_t,32768> table{};
    for (int i=0; i<32768; ++i) {
        int r=(i>>10)*8+4, g=((i>>5)&31)*8+4, b=(i&31)*8+4, best=1000000;
        for (int c : colors) {
            int dr=r-(c>>16), dg=g-((c>>8)&255), db=b-(c&255);
            int distance=dr*dr*3+dg*dg*5+db*db*2;
            if (distance<best) { best=distance; table[i]=c; }
        }
    }
    return table;
}

// Input may contain row padding. Output is tightly packed, opaque BGRA.
// Never read a neighbor across a row or display boundary.
inline bool render(const uint8_t *src, size_t stride, size_t w, size_t h, uint32_t *out) {
    if (!src || !out || !w || !h || w>32768 || h>32768 || w*h>limit || stride<w*4 || stride>1024*1024) return false;
    static const auto table = makePalette();
    constexpr int bayer[] = {0,8,2,10,12,4,14,6,3,11,1,9,15,7,13,5};
    std::vector<uint8_t> luma(w*h);
    for (size_t y=0; y<h; ++y) {
        const uint8_t *p = src+stride*y;
        for (size_t x=0; x<w; ++x, p+=4)
            luma[y*w+x] = (p[2]*77+p[1]*150+p[0]*29)>>8;
    }
    auto quantize = [](int value){ return std::clamp(value,0,255)>>3; };
    for (size_t y=0; y<h; ++y) {
        const uint8_t *p = src+stride*y;
        for (size_t x=0; x<w; ++x, p+=4) {
            size_t i=y*w+x;
            int l=luma[i], a=y?luma[i-w]:l, b=y+1<h?luma[i+w]:l;
            int d=x?luma[i-1]:l, e=x+1<w?luma[i+1]:l;
            int hi=std::max({a,b,d,e}), lo=std::min({a,b,d,e});
            int edge=hi-l, rim=l-lo, shade=(4*l-a-b-d-e)>>4;
            if (edge>32) shade-=std::min(39,(edge-32)*3/5);
            if (rim>48 && edge<22) shade+=std::min(14,(rim-48)/6);
            int grain=(bayer[(y&3)*4+(x&3)]*2-15)*(hi-lo<12?5:9)/15;
            if (l<18 || l>239) grain/=3;
            int offset=shade+grain, cold=std::max(0,112-l)/13, warm=std::max(0,l-145)/14;
            int red=quantize(p[2]+(p[2]-l)/7+offset+warm-cold/2);
            int green=quantize(p[1]+(p[1]-l)/7+offset+warm/3);
            int blue=quantize(p[0]+(p[0]-l)/7+offset+cold-warm);
            uint32_t color=table[(red<<10)|(green<<5)|blue];
            if (edge>75 && l<118) {
                int k=std::min(100,edge/2);
                int cr=((color>>16)*(256-k)+16*k)>>8;
                int cg=(((color>>8)&255)*(256-k)+19*k)>>8;
                int cb=((color&255)*(256-k)+38*k)>>8;
                color=(cr<<16)|(cg<<8)|cb;
            }
            out[i]=color|0xff000000u;
        }
    }
    return true;
}

inline bool verify() {
    Size normal=reduced(1920,1080,0), retina=reduced(3840,2160,0);
    Size odd=reduced(1281,721,4), large=reduced(7680,4320,0);
    if (normal.width!=960 || normal.height!=540 || retina.width!=1280 || retina.height!=720 ||
        odd.width!=321 || odd.height!=181 || !large.width || large.width*large.height>limit ||
        reduced(0,100,0).width || reduced(1920,1080,-1).width) return false;
    constexpr size_t stride=40;
    uint8_t input[stride*5] = {};
    uint32_t out[35] = {};
    if (render(input,27,7,5,out) || render(input,stride,0,1,out) ||
        render(input,65536,16384,16384,out) || !render(input,stride,1,1,out) || out[0]!=0xff080a14u) return false;
    for (size_t i=0; i<35; ++i) {
        uint8_t *p=input+(i/7)*stride+(i%7)*4;
        p[0]=uint8_t(i*31); p[1]=uint8_t(i*73); p[2]=uint8_t(i*i*53); p[3]=255;
    }
    if (!render(input,stride,7,5,out)) return false;
    // Reference result for the Windows palette, including the outlined edges.
    uint32_t hash=0x811c9dc5u;
    for (auto c : out) hash=(hash^c)*0x01000193u;
    return hash==0x05671ee5u;
}
}
