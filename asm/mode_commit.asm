; MS2133 视频模式提交。调用点替换掉的寄存器操作必须先执行。
; 组装开关由桌面程序或命令行传入，关闭的分支不占用固件空间。
    MOV  DPTR, #0xF04C
    MOVX A, @DPTR
    ORL  A, #0x01
    MOVX @DPTR, A

IF DISABLE_SHARPENING
    MOV  DPTR, #0xFC8E
    MOVX A, @DPTR
    ANL  A, #0xEE
    MOVX @DPTR, A
    MOV  DPTR, #0xFC8F
    MOVX A, @DPTR
    ANL  A, #0xFE
    MOVX @DPTR, A
ENDIF

IF NV12_ROI
    ; 只在 NV12 且 SDRAM 通道就绪时进入裁剪流程。
    MOV  A, 0x30
    CJNE A, #0x03, clear_xy_fast
    MOV  DPTR, #0xF5BF
    MOVX A, @DPTR
    CJNE A, #0x07, clear_xy_fast
    MOV  DPTR, #0x1CBA
    MOVX A, @DPTR
    JNZ  enter_roi

clear_xy_fast:
    ; 换回其他格式时清除两路 DMA 的 X/Y 偏移。
    CLR  A
    MOV  DPTR, #0xF59C
    MOVX @DPTR, A
    MOV  DPTR, #0xF59D
    MOVX @DPTR, A
    MOV  DPTR, #0xF59E
    MOVX @DPTR, A
    MOV  DPTR, #0xF59F
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9C
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9D
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9E
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9F
    MOVX @DPTR, A
IF FAST_SCANOUT
    MOV  DPTR, #0xF583
    MOV  A, #0x0A
    MOVX @DPTR, A
    MOV  DPTR, #0xFE83
    MOVX @DPTR, A
ENDIF
    RET

enter_roi:
    ; 保存 PSW 和第 0 组寄存器。
    PUSH 0xD0
    PUSH 0x00
    PUSH 0x01
    PUSH 0x02
    PUSH 0x03
    PUSH 0x04
    PUSH 0x05
    PUSH 0x06
    PUSH 0x07

    ; 输出宽 R6:R7，输出高 R0:R1。输入参数按大端存放。
    MOV  DPTR, #0x1DBD
    MOVX A, @DPTR
    MOV  R6, A
    INC  DPTR
    MOVX A, @DPTR
    MOV  R7, A
    MOV  DPTR, #0x1DBF
    MOVX A, @DPTR
    MOV  R0, A
    INC  DPTR
    MOVX A, @DPTR
    MOV  R1, A

    MOV  A, R6
    ORL  A, R7
    JNZ  out_nz
    LJMP clear_and_restore

out_nz:
    MOV  A, R6
    CJNE A, 0x00, not_square
    MOV  A, R7
    CJNE A, 0x01, not_square
    SJMP is_square
not_square:
    LJMP clear_and_restore

is_square:
    ; 输入宽 R4:R5，水平差值 R2:R3。输出超过输入时放弃裁剪。
    MOV  DPTR, #0x1DA8
    MOVX A, @DPTR
    MOV  R4, A
    INC  DPTR
    MOVX A, @DPTR
    MOV  R5, A
    CLR  C
    MOV  A, R5
    SUBB A, R7
    MOV  R3, A
    MOV  A, R4
    SUBB A, R6
    MOV  R2, A
    JNC  inw_ok
    LJMP clear_and_restore

inw_ok:
    ; 输入高减去正方形边长，结果留在 R0:R1。
    MOV  DPTR, #0x1DAA
    MOVX A, @DPTR
    MOV  R0, A
    INC  DPTR
    MOVX A, @DPTR
    MOV  R1, A
    CLR  C
    MOV  A, R1
    SUBB A, R7
    MOV  R1, A
    MOV  A, R0
    SUBB A, R6
    MOV  R0, A
    JNC  inh_ok
    LJMP clear_and_restore

inh_ok:
    ; 亮度 Y 偏移取差值的一半并向下对齐到偶数行。寄存器按小端写入。
    CLR  C
    MOV  A, R0
    RRC  A
    MOV  R0, A
    MOV  A, R1
    RRC  A
    MOV  R1, A
    MOV  A, R1
    ANL  A, #0xFE
    MOV  R1, A
    MOV  DPTR, #0xF59C
    MOV  A, R1
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R0
    MOVX @DPTR, A

    ; 色度 Y 偏移为亮度 Y 偏移的一半。
    CLR  C
    MOV  A, R0
    RRC  A
    MOV  R0, A
    MOV  A, R1
    RRC  A
    MOV  R1, A
    MOV  DPTR, #0xFE9C
    MOV  A, R1
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R0
    MOVX @DPTR, A

    ; 水平居中，X 偏移向下对齐到四个像素。
    CLR  C
    MOV  A, R2
    RRC  A
    MOV  R2, A
    MOV  A, R3
    RRC  A
    MOV  R3, A
    MOV  A, R3
    ANL  A, #0xFC
    MOV  R3, A

    MOV  DPTR, #0x1DE1
    MOVX A, @DPTR
    JZ   full_width

    ; 半宽 SDRAM。依次将输入宽、裁剪宽、X 偏移减半，水平放大两倍。
    CLR  C
    MOV  A, R4
    RRC  A
    MOV  R4, A
    MOV  A, R5
    RRC  A
    MOV  R5, A
    CLR  C
    MOV  A, R6
    RRC  A
    MOV  R6, A
    MOV  A, R7
    RRC  A
    MOV  R7, A
    CLR  C
    MOV  A, R2
    RRC  A
    MOV  R2, A
    MOV  A, R3
    RRC  A
    MOV  R3, A
    MOV  DPTR, #0xF632
    MOV  A, #0x80
    MOVX @DPTR, A
    MOV  DPTR, #0xF635
    MOVX A, @DPTR
    ORL  A, #0x01
    MOVX @DPTR, A
    SJMP apply_regs

full_width:
    ; 全宽 SDRAM。水平缩放保持 1:1。
    MOV  DPTR, #0xF632
    MOV  A, #0x82
    MOVX @DPTR, A
    MOV  DPTR, #0xF635
    MOVX A, @DPTR
    ANL  A, #0xFE
    MOVX @DPTR, A

apply_regs:
    ; 垂直缩放始终保持 1:1，预缩放器旁路。
    MOV  DPTR, #0xF633
    MOV  A, #0x82
    MOVX @DPTR, A
    MOV  DPTR, #0xF604
    MOVX A, @DPTR
    ANL  A, #0xC3
    ORL  A, #0x04
    MOVX @DPTR, A
    MOV  DPTR, #0xF605
    MOVX A, @DPTR
    ANL  A, #0x0F
    ORL  A, #0x30
    MOVX @DPTR, A

    ; 依次配置输入有效宽度、预缩放输出宽度和行缓冲宽度。
    MOV  DPTR, #0xF614
    MOV  A, R5
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R4
    MOVX @DPTR, A
    MOV  DPTR, #0xF61D
    MOV  A, R5
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R4
    MOVX @DPTR, A
    MOV  DPTR, #0xF11C
    MOV  A, R5
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R4
    MOVX @DPTR, A

    ; 输入有效高度沿用原始输入高。
    MOV  DPTR, #0x1DAA
    MOVX A, @DPTR
    MOV  R0, A
    INC  DPTR
    MOVX A, @DPTR
    MOV  R1, A
    MOV  DPTR, #0xF616
    MOV  A, R1
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R0
    MOVX @DPTR, A

    ; 水平缩放源宽为实际裁剪宽，其余三个尺寸为输出边长。
    MOV  DPTR, #0xF622
    MOV  A, R7
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R6
    MOVX @DPTR, A
    MOV  DPTR, #0x1DBD
    MOVX A, @DPTR
    MOV  R0, A
    INC  DPTR
    MOVX A, @DPTR
    MOV  R1, A
    MOV  DPTR, #0xF624
    MOV  A, R1
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R0
    MOVX @DPTR, A
    MOV  DPTR, #0xF626
    MOV  A, R1
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R0
    MOVX @DPTR, A
    MOV  DPTR, #0xF628
    MOV  A, R1
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R0
    MOVX @DPTR, A

    ; DMA 写入步长。两路都使用 SDRAM 宽度除以 4。
    CLR  C
    MOV  A, R4
    RRC  A
    MOV  R4, A
    MOV  A, R5
    RRC  A
    MOV  R5, A
    CLR  C
    MOV  A, R4
    RRC  A
    MOV  R4, A
    MOV  A, R5
    RRC  A
    MOV  R5, A
    MOV  DPTR, #0xF597
    MOV  A, R5
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R4
    MOVX @DPTR, A
    MOV  DPTR, #0xFE97
    MOV  A, R5
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R4
    MOVX @DPTR, A

    ; DMA 读取宽度。两路都使用裁剪宽度除以 4。
    CLR  C
    MOV  A, R6
    RRC  A
    MOV  R6, A
    MOV  A, R7
    RRC  A
    MOV  R7, A
    CLR  C
    MOV  A, R6
    RRC  A
    MOV  R6, A
    MOV  A, R7
    RRC  A
    MOV  R7, A
    MOV  DPTR, #0xF599
    MOV  A, R7
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R6
    MOVX @DPTR, A
    MOV  DPTR, #0xFE99
    MOV  A, R7
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R6
    MOVX @DPTR, A

    ; DMA 水平起点。两路都使用 SDRAM 中的 X 偏移除以 4。
    CLR  C
    MOV  A, R2
    RRC  A
    MOV  R2, A
    MOV  A, R3
    RRC  A
    MOV  R3, A
    CLR  C
    MOV  A, R2
    RRC  A
    MOV  R2, A
    MOV  A, R3
    RRC  A
    MOV  R3, A
    MOV  DPTR, #0xF59E
    MOV  A, R3
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R2
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9E
    MOV  A, R3
    MOVX @DPTR, A
    INC  DPTR
    MOV  A, R2
    MOVX @DPTR, A

IF FAST_SCANOUT
    ; 低延迟扫描时缩短两路 DMA 仲裁时间片。
    MOV  DPTR, #0xF583
    MOV  A, #0x03
    MOVX @DPTR, A
    MOV  DPTR, #0xFE83
    MOVX @DPTR, A
ENDIF

    ; 提交影子寄存器并重载缩放系数。
    MOV  DPTR, #0xF65E
    CLR  A
    MOVX @DPTR, A
    MOV  DPTR, #0xF600
    MOVX A, @DPTR
    ORL  A, #0x01
    MOVX @DPTR, A
    MOV  DPTR, #0xF620
    MOVX A, @DPTR
    ORL  A, #0x01
    MOVX @DPTR, A
    SJMP restore_ret

clear_and_restore:
    ; 非正方形或尺寸无效时清除两路偏移，恢复原始仲裁时间片。
    CLR  A
    MOV  DPTR, #0xF59C
    MOVX @DPTR, A
    MOV  DPTR, #0xF59D
    MOVX @DPTR, A
    MOV  DPTR, #0xF59E
    MOVX @DPTR, A
    MOV  DPTR, #0xF59F
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9C
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9D
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9E
    MOVX @DPTR, A
    MOV  DPTR, #0xFE9F
    MOVX @DPTR, A
    MOV  DPTR, #0xF65E
    MOVX @DPTR, A
IF FAST_SCANOUT
    MOV  DPTR, #0xF583
    MOV  A, #0x0A
    MOVX @DPTR, A
    MOV  DPTR, #0xFE83
    MOVX @DPTR, A
ENDIF
    MOV  DPTR, #0xF600
    MOVX A, @DPTR
    ORL  A, #0x01
    MOVX @DPTR, A

restore_ret:
    POP  0x07
    POP  0x06
    POP  0x05
    POP  0x04
    POP  0x03
    POP  0x02
    POP  0x01
    POP  0x00
    POP  0xD0
ENDIF
    RET
