; MJPEG 冷启动时打开四个时钟门，恢复 ACC 和原始 DPTR 后转入初始化函数。
; DPTR_ADDR 和 ORIG_TARGET 来自当前固件的调用点。
    PUSH 0xE0               ; ACC
    MOV  DPTR, #0xF04C
    MOVX A, @DPTR
    ORL  A, #0x04
    MOVX @DPTR, A

    MOV  DPTR, #0xF004
    MOVX A, @DPTR
    ORL  A, #0x10
    MOVX @DPTR, A

    MOV  DPTR, #0xF00C
    MOVX A, @DPTR
    ORL  A, #0x04
    MOVX @DPTR, A

    MOV  DPTR, #0xF008
    MOVX A, @DPTR
    ORL  A, #0x04
    MOVX @DPTR, A

    POP  0xE0
    MOV  DPTR, #DPTR_ADDR
    LJMP ORIG_TARGET
