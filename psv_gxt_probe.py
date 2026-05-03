from __future__ import annotations

import argparse
import json
import struct
from pathlib import Path


def u32(data: bytes, off: int, endian: str) -> int:
    return struct.unpack_from('<I' if endian == 'little' else '>I', data, off)[0]


def parse_phyre(data: bytes):
    if data[:4] == b'PHYR':
        endian = 'big'
    elif data[:4] == b'RYHP':
        endian = 'little'
    else:
        raise ValueError('not a PHYR/RYHP file')

    h = {
        'endianness': endian,
        'marker': data[:4].decode('latin1'),
        'header_size': u32(data, 4, endian),
        'packed_namespace_size': u32(data, 8, endian),
        'platform_id_raw_hex': data[12:16].hex(' ').upper(),
        'instance_list_count': u32(data, 16, endian),
        'array_fixup_size': u32(data, 20, endian),
        'array_fixup_count': u32(data, 24, endian),
        'pointer_fixup_size': u32(data, 28, endian),
        'pointer_fixup_count': u32(data, 32, endian),
        'pointer_array_fixup_size': u32(data, 36, endian),
        'pointer_array_fixup_count': u32(data, 40, endian),
        'pointers_in_arrays_count': u32(data, 44, endian),
        'user_fixup_count': u32(data, 48, endian),
        'user_fixup_data_size': u32(data, 52, endian),
        'total_data_size': u32(data, 56, endian),
        'header_class_instance_count': u32(data, 60, endian),
        'header_class_child_count': u32(data, 64, endian),
    }
    if h['platform_id_raw_hex'] == '01 4D 58 47':
        h['platform'] = 'GXM/PSVita'
        h['gxm_texture_buffer_size'] = u32(data, 80, endian)
    elif h['platform_id_raw_hex'] == '47 43 4D 00':
        h['platform'] = 'GCM/PS3'
    else:
        h['platform'] = 'unknown'

    cur = h['header_size'] + h['packed_namespace_size']
    instances = []
    object_data_size = 0
    for i in range(h['instance_list_count']):
        rec = cur + i * 36
        item = {
            'index': i,
            'class_id': u32(data, rec + 0, endian),
            'count': u32(data, rec + 4, endian),
            'size': u32(data, rec + 8, endian),
            'objects_size': u32(data, rec + 12, endian),
            'arrays_size': u32(data, rec + 16, endian),
            'file_offset': rec,
        }
        instances.append(item)
        object_data_size += item['size']

    cur += h['instance_list_count'] * 36
    object_data_off = cur
    cur += object_data_size
    user_fixup_data_off = cur
    cur += h['user_fixup_data_size']
    user_fixup_table_off = cur
    cur += h['user_fixup_count'] * 12
    cur += h['header_class_instance_count'] * 4
    cur += h['header_class_child_count'] * 16
    cur += h['pointer_array_fixup_size']
    cur += h['pointer_fixup_size']
    cur += h['array_fixup_size']
    platform_off = cur
    return h, {
        'instances': instances,
        'object_data': {'offset': object_data_off, 'size': object_data_size},
        'user_fixup_data': {'offset': user_fixup_data_off, 'size': h['user_fixup_data_size']},
        'user_fixup_table': {'offset': user_fixup_table_off, 'size': h['user_fixup_count'] * 12},
        'platform_data': {'offset': platform_off, 'size': len(data) - platform_off},
    }


def expected_bc_size(w: int, h: int, mip_count: int, block_bytes: int) -> int:
    total = 0
    for level in range(max(1, mip_count)):
        lw = max(1, w >> level)
        lh = max(1, h >> level)
        total += max(1, (lw + 3) // 4) * max(1, (lh + 3) // 4) * block_bytes
    return total


def parse_gxt(data: bytes, off: int):
    if data[off:off + 4] != b'GXT\0':
        return None
    version, texture_count, data_off, data_size, p4_count, p4_off, p4_size = struct.unpack_from('<7I', data, off + 4)
    entries = []
    table = off + 0x20
    for i in range(texture_count):
        eoff = table + i * 0x20
        raw = data[eoff:eoff + 0x20]
        tex_data_off, tex_data_size, palette_index, flags0, flags1, format_word, wh_word, mip_word = struct.unpack_from('<8I', raw, 0)
        fmt_byte = (format_word >> 24) & 0xFF
        width = wh_word & 0xFFFF
        height = (wh_word >> 16) & 0xFFFF
        mip_count = mip_word & 0xFF
        if fmt_byte == 0x87:
            name = 'UBC3_ABGR / BC3 / DXT5'
            expected = expected_bc_size(width, height, mip_count, 16)
        elif fmt_byte == 0x85:
            name = 'U8U8U8U8 / RGBA8-like'
            expected = width * height * 4
        elif fmt_byte == 0x86:
            name = 'UBC1_ABGR / BC1 / DXT1'
            expected = expected_bc_size(width, height, mip_count, 8)
        else:
            name = f'unknown GXM format byte 0x{fmt_byte:02X}'
            expected = None
        entries.append({
            'index': i,
            'entry_offset': eoff,
            'data_offset_relative_to_gxt': tex_data_off,
            'data_offset_absolute': off + tex_data_off,
            'data_size': tex_data_size,
            'palette_index': palette_index,
            'flags0': flags0,
            'flags1': flags1,
            'format_word': f'0x{format_word:08X}',
            'format_byte': f'0x{fmt_byte:02X}',
            'format_guess': name,
            'width': width,
            'height': height,
            'mipmap_count': mip_count,
            'expected_payload_size': expected,
            'size_matches_expected': expected == tex_data_size if expected is not None else None,
        })
    return {
        'magic': 'GXT\\0',
        'offset': off,
        'version': f'0x{version:08X}',
        'texture_count': texture_count,
        'data_offset': data_off,
        'data_size': data_size,
        'palette_count': p4_count,
        'palette_offset': p4_off,
        'palette_size': p4_size,
        'entries': entries,
    }


def main():
    ap = argparse.ArgumentParser(description='Read-only PSV/GXM Phyre .dds.phyre probe')
    ap.add_argument('file')
    ap.add_argument('-o', '--output')
    args = ap.parse_args()
    path = Path(args.file)
    data = path.read_bytes()
    header, layout = parse_phyre(data)
    gxt = parse_gxt(data, layout['platform_data']['offset'])
    report = {'file': str(path), 'file_size': len(data), 'phyre_header': header, 'layout': layout, 'gxt': gxt}
    text = json.dumps(report, ensure_ascii=False, indent=2)
    if args.output:
        Path(args.output).write_text(text, encoding='utf-8')
    print(text)


if __name__ == '__main__':
    main()
